using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace KeepSake.API.Services;

public interface IEmailNotificationService
{
    bool IsConfigured { get; }
    Task<bool> SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default);
}

public sealed class EmailNotificationService(IConfiguration configuration, ILogger<EmailNotificationService> logger)
    : IEmailNotificationService
{
    private string? Host => configuration["Email:Smtp:Host"];
    private int Port => configuration.GetValue<int>("Email:Smtp:Port", 587);
    private string? Username => configuration["Email:Smtp:Username"];
    private string? Password => configuration["Email:Smtp:Password"];
    private string? FromAddress => configuration["Email:FromAddress"];
    private string FromName => configuration["Email:FromName"] ?? "KeepSake";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(Username) &&
        !string.IsNullOrWhiteSpace(Password) &&
        !string.IsNullOrWhiteSpace(FromAddress);

    public async Task<bool> SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        var host = Host;
        var username = Username;
        var password = Password;
        var fromAddress = FromAddress;

        if (string.IsNullOrWhiteSpace(host) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password) ||
            string.IsNullOrWhiteSpace(fromAddress))
        {
            logger.LogWarning("Email notification to {Recipient} was not sent because SMTP settings are incomplete.", recipient);
            return false;
        }

        try
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(FromName, fromAddress));
            message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = subject;
            message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

            using var client = new SmtpClient();
            await client.ConnectAsync(host, Port, SecureSocketOptions.StartTlsWhenAvailable, cancellationToken);
            await client.AuthenticateAsync(username, password, cancellationToken);
            await MailKit.IMailTransportExtensions.SendAsync(client, message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to send email notification to {Recipient}.", recipient);
            return false;
        }
    }
}
