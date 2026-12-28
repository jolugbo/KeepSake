using KeepSake.Domain;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using MimeKit.Utils;

namespace KeepSake.API.Services;

/// <summary>Delivers one message over SMTP and returns the mail server's reply. Throws when delivery fails.</summary>
public sealed class SmtpEmailSender(IConfiguration configuration)
{
    private static readonly TimeSpan SmtpTimeout = TimeSpan.FromSeconds(30);
    private string? Host => configuration["Email:Smtp:Host"];
    private int Port => configuration.GetValue("Email:Smtp:Port", 587);
    private string? Username => configuration["Email:Smtp:Username"];
    private string? Password => configuration["Email:Smtp:Password"];
    public string? FromAddress => configuration["Email:FromAddress"];
    private string FromName => configuration["Email:FromName"] ?? "DearMemory";

    public string[] MissingSettings => new (string Name, string? Value)[]
    {
        ("Email:Smtp:Host", Host), ("Email:Smtp:Username", Username),
        ("Email:Smtp:Password", Password), ("Email:FromAddress", FromAddress)
    }.Where(setting => string.IsNullOrWhiteSpace(setting.Value)).Select(setting => setting.Name).ToArray();

    public bool IsConfigured => MissingSettings.Length == 0;

    public async Task<string> SendAsync(EmailMessage email, string? replyTo, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new InvalidOperationException($"Email settings are missing: {string.Join(", ", MissingSettings)}.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SmtpTimeout);
        var from = new MailboxAddress(FromName, FromAddress!);
        var domain = FromAddress![(FromAddress!.LastIndexOf('@') + 1)..];
        var body = new BodyBuilder { HtmlBody = email.HtmlBody, TextBody = email.TextBody };
        EmailLogo.AttachIfUsed(body);
        var message = new MimeMessage
        {
            Subject = email.Subject,
            Date = DateTimeOffset.UtcNow,
            // Without this the ID carries the sending computer's name, which spam filters distrust.
            MessageId = MimeUtils.GenerateMessageId(domain),
            Body = body.ToMessageBody()
        };
        message.From.Add(from);
        message.To.Add(MailboxAddress.Parse(email.Recipient));
        if (!string.IsNullOrWhiteSpace(replyTo)) message.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        message.Headers.Add("Auto-Submitted", "auto-generated");

        using var client = new SmtpClient { Timeout = (int)SmtpTimeout.TotalMilliseconds, LocalDomain = domain };
        try
        {
            // Port 465 expects TLS from the first byte; other ports upgrade with STARTTLS.
            var security = Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(Host!, Port, security, timeout.Token);
            await client.AuthenticateAsync(Username!, Password!, timeout.Token);
            var response = await MailKit.IMailTransportExtensions.SendAsync(client, message, timeout.Token);
            // The server has accepted the message, so a failed goodbye must not cause a second send.
            try { await client.DisconnectAsync(true, timeout.Token); } catch (Exception) when (!cancellationToken.IsCancellationRequested) { }
            return response.ResponseText;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The mail server did not finish within {SmtpTimeout.TotalSeconds:N0} seconds.");
        }
    }
}

/// <summary>Sends queued emails in the background and retries failures, so no customer waits on the mail server.</summary>
public sealed class EmailDispatcher(
    IServiceScopeFactory scopes,
    SmtpEmailSender sender,
    ILogger<EmailDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6)];
    private bool warnedAboutSettings;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        do
        {
            try { await SendDueAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "The email queue could not be processed. It will be tried again."); }
        } while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken token)
    {
        try { return await timer.WaitForNextTickAsync(token); }
        catch (OperationCanceledException) { return false; }
    }

    private async Task SendDueAsync(CancellationToken cancellationToken)
    {
        if (!sender.IsConfigured)
        {
            if (!warnedAboutSettings)
                logger.LogWarning("Emails are waiting because settings are missing: {Settings}.", string.Join(", ", sender.MissingSettings));
            warnedAboutSettings = true;
            return;
        }
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KeepSakeDbContext>();
        var now = DateTime.UtcNow;
        var due = await db.EmailMessages
            .Where(email => email.Status == EmailStatus.Pending && email.NextAttemptAt <= now)
            .OrderBy(email => email.NextAttemptAt).Take(20).ToListAsync(cancellationToken);
        if (due.Count == 0) return;
        var replyTo = await NotificationService.GetBusinessAddressAsync(db, sender, cancellationToken);

        foreach (var email in due)
        {
            email.Attempts++;
            email.UpdatedAt = DateTime.UtcNow;
            try
            {
                email.ServerResponse = Trim(await sender.SendAsync(email, replyTo, cancellationToken));
                email.Status = EmailStatus.Sent;
                email.SentAt = DateTime.UtcNow;
                email.LastError = null;
                // Bodies can hold private links, so they are not kept once delivered.
                email.HtmlBody = null;
                email.TextBody = null;
                logger.LogInformation("Email {EmailId} ({Kind}) accepted by the mail server.", email.Id, email.Kind);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                email.LastError = Trim(exception.Message);
                var permanent = exception is SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } refused && (int)refused.StatusCode >= 500
                    || exception is ParseException;
                if (permanent || email.Attempts > RetryDelays.Length) email.Status = EmailStatus.Failed;
                else email.NextAttemptAt = DateTime.UtcNow + RetryDelays[email.Attempts - 1];
                logger.LogError(exception, "Email {EmailId} ({Kind}) failed on attempt {Attempt}.", email.Id, email.Kind, email.Attempts);
            }
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private static string Trim(string value) => value.Length > 500 ? value[..500] : value;
}
