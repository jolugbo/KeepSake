using System.Globalization;
using KeepSake.Domain;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Services;

/// <summary>
/// Every email the platform sends. Methods add the email to the caller's database context;
/// it is stored by the caller's SaveChanges, together with the change it reports.
/// </summary>
public sealed class NotificationService(KeepSakeDbContext db, IConfiguration configuration, SmtpEmailSender sender)
{
    public const string BusinessAddressKey = "notifications.businessEmail";
    private string BaseUrl => (configuration["Frontend:BaseUrl"] ?? "").TrimEnd('/');
    private string Currency => configuration["Paystack:Currency"] ?? "NGN";
    private EmailTemplate New() => new(BaseUrl);
    private string Money(decimal value, string? currency = null) =>
        $"{currency ?? Currency} {value.ToString("N2", CultureInfo.InvariantCulture)}";
    // Nigeria is one hour ahead of UTC all year.
    private static string LagosTime(DateTime utc) =>
        utc.AddHours(1).ToString("d MMMM yyyy, h:mm tt", CultureInfo.InvariantCulture) + " (Lagos time)";
    private static string Path(string path, string name, string value) => $"{path}?{name}={Uri.EscapeDataString(value)}";

    public static async Task<string?> GetBusinessAddressAsync(KeepSakeDbContext db, SmtpEmailSender sender, CancellationToken token)
    {
        var saved = await db.SiteSettings.AsNoTracking().Where(x => x.Key == BusinessAddressKey).Select(x => x.Value).FirstOrDefaultAsync(token);
        return string.IsNullOrWhiteSpace(saved) ? sender.FromAddress : saved;
    }

    private EmailMessage Queue(string kind, string? recipient, string subject, EmailTemplate template, Guid? orderId = null)
    {
        var body = template.Render();
        var email = new EmailMessage
        {
            Kind = kind,
            Recipient = recipient?.Trim() ?? "",
            Subject = subject.ReplaceLineEndings(" "),
            HtmlBody = body.Html,
            TextBody = body.Text,
            OrderId = orderId
        };
        if (email.Subject.Length > 300) email.Subject = email.Subject[..300];
        if (email.Recipient.Length > 0) db.EmailMessages.Add(email);
        return email;
    }

    private async Task QueueForBusinessAsync(string kind, string subject, EmailTemplate template, CancellationToken token, Guid? orderId = null) =>
        Queue(kind, await GetBusinessAddressAsync(db, sender, token), subject, template, orderId);

    // Accounts

    public void Welcome(ApplicationUser user, string verifyToken) =>
        Queue("Welcome", user.Email, "Welcome to DearMemory: confirm your email", New()
            .Heading("Welcome to DearMemory").Greeting(user.FullName)
            .Paragraph("Your account is ready. Confirm your email address so we can show you any orders you have already placed with it.")
            .Button("Confirm my email", VerifyPath(user, verifyToken))
            .Note("If you did not create this account, you can ignore this email."));

    /// <summary>For someone an admin added: they choose their own password, which also confirms their address.</summary>
    public void Invitation(ApplicationUser user, string role, string token)
    {
        var access = role switch
        {
            "SuperAdmin" or "Admin" => "You have been added to the DearMemory team. You can manage orders, events, products and customers.",
            "Designer" => "You have been added to DearMemory as a designer. You can open the design jobs assigned to you and upload proofs.",
            "Owner" => "A DearMemory account has been created for you. You can follow your orders, approve your proofs and look after your event.",
            _ => "A DearMemory account has been created for you. You can follow your orders and approve your proofs."
        };
        Queue("Invitation", user.Email, "You have been invited to DearMemory", New()
            .Heading("Your account is ready").Greeting(user.FullName)
            .Paragraph(access).Paragraph("Choose a password to start using it. You will sign in with this email address.")
            .Button("Set my password", $"/reset-password?invite=1&email={Uri.EscapeDataString(user.Email ?? "")}&token={Uri.EscapeDataString(token)}")
            .Note("The link works for 24 hours. After that, use \"Forgot your password?\" on the sign-in page to get a new one. If you did not expect this, you can ignore this email."));
    }

    public void ConfirmEmail(ApplicationUser user, string verifyToken) =>
        Queue("Confirm email", user.Email, "Confirm your DearMemory email", New()
            .Heading("Confirm your email").Greeting(user.FullName)
            .Paragraph("Use the link below to confirm that this email address is yours.")
            .Button("Confirm my email", VerifyPath(user, verifyToken)));

    private static string VerifyPath(ApplicationUser user, string token) =>
        $"/verify-email?user={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(token)}";

    public void PasswordReset(ApplicationUser user, string token) =>
        Queue("Password reset", user.Email, "Reset your DearMemory password", New()
            .Heading("Reset your password").Greeting(user.FullName)
            .Paragraph("We received a request to reset your password. Choose a new one with the link below.")
            .Button("Choose a new password", $"/reset-password?email={Uri.EscapeDataString(user.Email ?? "")}&token={Uri.EscapeDataString(token)}")
            .Note("The link works for 24 hours. If you did not ask for this, ignore this email and your password stays the same."));

    public void PasswordChanged(ApplicationUser user) =>
        Queue("Password changed", user.Email, "Your DearMemory password was changed", New()
            .Heading("Your password was changed").Greeting(user.FullName)
            .Paragraph("Your password was just changed and other devices were signed out.")
            .Note("If this was not you, reset your password straight away and reply to this email."));

    public void RoleChanged(ApplicationUser user, string role)
    {
        var (access, path) = role switch
        {
            "SuperAdmin" or "Admin" => ("You can now manage orders, events, products and customers.", "/admin"),
            "Designer" => ("You can now open the design jobs assigned to you and upload proofs.", "/designer"),
            _ => ("You can view your orders and approve your proofs from your account.", "/account")
        };
        Queue("Access changed", user.Email, "Your DearMemory access has changed", New()
            .Heading("Your access has changed").Greeting(user.FullName)
            .Paragraph(access).Paragraph("Please sign in again to use it.").Button("Sign in", Path("/login", "next", path)));
    }

    // Orders and payments

    public async Task OrderPlacedAsync(Order order, string trackingToken, CancellationToken token)
    {
        var items = order.Items.Select(item => ($"{item.ProductName} × {item.Quantity}", (string?)Money(item.LineTotal))).ToArray();
        (string, string?)[] totals =
        [
            ("Event discount", order.DiscountAmount > 0 ? $"-{Money(order.DiscountAmount)}" : null),
            ("Order total", Money(order.TotalAmount)), ("50% deposit due now", Money(order.DepositAmount)), ("Balance due later", Money(order.BalanceAmount))
        ];
        Queue("Order received", order.CustomerEmail, $"We received your order {order.OrderNumber}", New()
            .Heading("Thank you for your order").Greeting(order.CustomerName)
            .Paragraph($"We received order {order.OrderNumber}. Work begins once the deposit is paid. If you have already paid, your receipt follows separately.")
            .Details([.. items, .. totals])
            .Button("View your order", Path("/track", "token", trackingToken))
            .Note("Prices include VAT. Delivery is charged separately and will be confirmed with you. Keep this email: the link is private to your order."), order.Id);
        await QueueForBusinessAsync("New order alert", $"New order {order.OrderNumber} from {order.CustomerName}", New()
            .Heading("A new order has arrived")
            .Paragraph($"{order.CustomerName} placed order {order.OrderNumber}. The deposit has not been confirmed yet.")
            .Details([("Customer", order.CustomerName), ("Email", order.CustomerEmail), ("Phone", order.CustomerPhone), ("Event", order.EventName), .. items, .. totals])
            .Button("Open admin", "/admin"), token, order.Id);
    }

    public async Task PaymentReceivedAsync(Order order, Payment payment, CancellationToken token)
    {
        var deposit = payment.Purpose == PaymentPurpose.Deposit;
        var receipt = PaymentReceipt.From(payment, order);
        (string, string?)[] rows =
        [
            ("Receipt", payment.Reference), ("Order", order.OrderNumber), ("Payment", deposit ? "50% deposit" : "Balance"),
            ("Amount paid", Money(payment.Amount, payment.Currency)), ("Balance remaining", Money(deposit ? order.BalanceAmount : 0, payment.Currency))
        ];
        Queue("Payment receipt", order.CustomerEmail, $"Payment receipt for order {order.OrderNumber}", New()
            .LogoBanner("Payment receipt")
            .Heading("Payment received").Greeting(order.CustomerName)
            .Paragraph(deposit
                ? "Thank you. Your deposit is confirmed and we can start on your order."
                : "Thank you. Your order is now paid in full.")
            .Receipt(receipt, deposit ? "50% deposit" : "Balance", LagosTime(receipt.PaidAt), value => Money(value, payment.Currency))
            .Details(("Order", order.OrderNumber), ("Receipt", payment.Reference), ("Event", order.EventName))
            .Button("See your order", Path("/login", "next", "/account"))
            .Note("Prices include VAT. Delivery is charged separately and will be confirmed with you.")
            .Note("Sign in, or create an account with this email address, to follow your order and approve proofs."), order.Id);
        await QueueForBusinessAsync("Payment alert", $"{(deposit ? "Deposit" : "Balance")} paid for {order.OrderNumber}", New()
            .Heading(deposit ? "Deposit paid" : "Balance paid")
            .Paragraph(deposit ? "This order is ready to be assigned to a designer, unless the customer designs it themselves." : "This order is paid in full.")
            .Details([("Customer", order.CustomerName), .. rows]).Button("Open admin", "/admin"), token, order.Id);
    }

    public void OrderStatusChanged(Order order)
    {
        var (subject, heading, message) = order.Status switch
        {
            OrderStatus.PendingDeposit => ("is waiting for its deposit", "Your deposit is due", "We will start on your order as soon as the 50% deposit is paid."),
            OrderStatus.DepositPaid => ("deposit is confirmed", "Your deposit is confirmed", "We can now start on your order."),
            OrderStatus.BalancePending => ("has a balance due", "Your balance is due", "Please pay the remaining balance so your keepsake can go to print."),
            OrderStatus.Paid => ("is paid in full", "Your order is paid in full", "Thank you. There is nothing more to pay for the items in this order."),
            OrderStatus.ReadyForPrint => ("is ready for print", "Ready for print", "Your design is final and is on its way to the printer."),
            OrderStatus.InProduction => ("is being made", "Your keepsake is being made", "Your order is in production. We will email you when it is complete."),
            OrderStatus.Completed => ("is complete", "Your order is complete", "Your keepsake is finished. We hope you love it."),
            _ => ("was cancelled", "Your order was cancelled", "This order has been cancelled. Reply to this email if you have questions about it or about a payment.")
        };
        var template = New().Heading(heading).Greeting(order.CustomerName).Paragraph(message)
            .Details(("Order", order.OrderNumber), ("Balance due", order.Status == OrderStatus.BalancePending ? Money(order.BalanceAmount) : null));
        if (order.Status != OrderStatus.Cancelled) template.Button("See your order", Path("/login", "next", "/account"));
        Queue("Order update", order.CustomerEmail, $"Order {order.OrderNumber} {subject}", template, order.Id);
    }

    // Design and proofs

    public void DesignerAssigned(Order order, ApplicationUser designer) =>
        Queue("Design job assigned", designer.Email, $"New design job: {order.OrderNumber}", New()
            .Heading("You have a new design job").Greeting(designer.FullName)
            .Paragraph("An order has been assigned to you. Upload a proof when the design is ready for the customer to review.")
            .Details([("Order", order.OrderNumber), ("Event", order.EventName), ("Event date", order.EventDate?.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)),
                .. order.Items.Select(item => (item.ProductName, (string?)$"× {item.Quantity}"))])
            .Button("Open your workspace", Path("/login", "next", "/designer")), order.Id);

    public void ProofReady(Order order, Proof proof) =>
        Queue("Proof ready", order.CustomerEmail, $"Your proof is ready to review: {order.OrderNumber}", New()
            .Heading("Your proof is ready").Greeting(order.CustomerName)
            .Paragraph($"Proof {proof.RevisionNumber} for order {order.OrderNumber} is ready. Check names, spellings, dates and photos, then approve it or ask for changes.")
            .Quote(proof.DesignerNote)
            .Button("Review your proof", Path("/login", "next", "/account"))
            .Note("Sign in with this email address. If you do not have an account yet, create one with this address and confirm it."), order.Id);

    public async Task ProofDecidedAsync(Order order, Proof proof, ApplicationUser? designer, CancellationToken token)
    {
        var approved = proof.Status == ProofStatus.Approved;
        var kind = approved ? "Proof approved" : "Changes requested";
        var subject = approved ? $"Proof approved: {order.OrderNumber}" : $"Changes requested: {order.OrderNumber}";
        EmailTemplate Build(string? name, string label, string path) => New().Heading(kind).Greeting(name)
            .Paragraph(approved
                ? $"The customer approved proof {proof.RevisionNumber} for order {order.OrderNumber}."
                : $"The customer asked for changes to proof {proof.RevisionNumber} for order {order.OrderNumber}.")
            .Quote(proof.GeneralComment).Button(label, path);
        if (designer is not null)
            Queue(kind, designer.Email, subject, Build(designer.FullName, "Open your workspace", Path("/login", "next", "/designer")), order.Id);
        await QueueForBusinessAsync(kind, subject, Build(null, "Open admin", "/admin"), token, order.Id);
        if (approved)
            Queue("Approval confirmed", order.CustomerEmail, $"You approved your proof: {order.OrderNumber}", New()
                .Heading("Thank you for approving your proof").Greeting(order.CustomerName)
                .Paragraph($"You approved proof {proof.RevisionNumber} for order {order.OrderNumber}. It will be printed exactly as shown.")
                .Note("If you spot a mistake, reply to this email straight away."), order.Id);
    }

    public async Task TravelBookSubmittedAsync(Order order, TravelBook book, CancellationToken token)
    {
        Queue("Travel Book submitted", order.CustomerEmail, $"We received your Travel Book design: {order.OrderNumber}", New()
            .Heading("Your Travel Book is with us").Greeting(order.CustomerName)
            .Paragraph($"\"{book.Title}\" has been submitted for print review. The design is now locked, and you can still download the digital PDF from the editor.")
            .Details(("Order", order.OrderNumber), ("Pages", book.PageCount.ToString(CultureInfo.InvariantCulture))), order.Id);
        await QueueForBusinessAsync("Travel Book alert", $"Travel Book ready for print review: {order.OrderNumber}", New()
            .Heading("A Travel Book was submitted")
            .Details(("Order", order.OrderNumber), ("Customer", order.CustomerName), ("Title", book.Title), ("Pages", book.PageCount.ToString(CultureInfo.InvariantCulture)))
            .Button("Open the print queue", "/admin"), token, order.Id);
    }

    // Events

    public void EventPublished(Event item, ApplicationUser owner) =>
        Queue("Event page live", owner.Email, $"The guest page for {item.Name} is live", New()
            .Heading("Your guest page is live").Greeting(owner.FullName)
            .Paragraph($"Guests can now visit the page for {item.Name}, share their photos and order their own copies.")
            .Details(("Event date", item.EventDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)), ("Guest discount", $"{item.GuestDiscountPercent:0.##}%"))
            .Button("Open the guest page", $"/event/{Uri.EscapeDataString(item.GuestCode)}")
            .Note("Share the link only with your guests: anyone who has it can open the page."));

    /// <summary>Tells the event owner about new guest photos, at most once an hour for each event.</summary>
    public async Task GuestPhotoReceivedAsync(Event item, ApplicationUser? owner, CancellationToken token)
    {
        var recipient = owner?.Email ?? await GetBusinessAddressAsync(db, sender, token);
        var subject = $"New guest photos to review for {item.Name}".ReplaceLineEndings(" ");
        if (await SentThisHourAsync("Guest photos", recipient, subject, token)) return;
        Queue("Guest photos", recipient, subject, New()
            .Heading("Guests are sharing photos").Greeting(owner?.FullName)
            .Paragraph($"New photos for {item.Name} are waiting for review. They stay hidden until they are approved.")
            .Button("Review photos", Path("/login", "next", "/account"))
            .Note("We send this at most once an hour, however many photos arrive."));
    }

    private Task<bool> SentThisHourAsync(string kind, string? recipient, string subject, CancellationToken token)
    {
        var since = DateTime.UtcNow.AddHours(-1);
        return db.EmailMessages.AnyAsync(email => email.Kind == kind && email.Recipient == recipient &&
            email.Subject == subject && email.CreatedAt > since, token);
    }

    // Photos sent to the designer

    /// <summary>Tells the designer about new photos, or the business while no designer is assigned. At most once an hour.</summary>
    public async Task PhotosAddedAsync(string name, string? photographer, Order? order, ApplicationUser? designer, CancellationToken token)
    {
        var recipient = designer?.Email ?? await GetBusinessAddressAsync(db, sender, token);
        var subject = $"New photos for {name}".ReplaceLineEndings(" ");
        if (await SentThisHourAsync("Photos added", recipient, subject, token)) return;
        var template = New().Heading("New photos to work on").Greeting(designer?.FullName)
            .Paragraph(photographer is null
                ? $"The customer is uploading photos for {name}. Each one shows what they want done."
                : $"The photographer {photographer} is uploading photos for {name}. The customer marks the ones that need editing.");
        if (designer is null) template.Paragraph("No designer is assigned yet, so nobody else has been told.").Button("Open admin", "/admin");
        else template.Button("Open the photos", Path("/login", "next", order is null ? "/designer" : $"/photo-studio/{order.Id}"));
        Queue("Photos added", recipient, subject, template.Note("We send this at most once an hour, however many photos arrive."), order?.Id);
    }

    public void PhotographerInvited(PhotographerInvite invite, string ownerName, string name, string token) =>
        Queue("Photographer invited", invite.Email, $"{ownerName} invites you to upload photos for {name}", New()
            .Heading("Upload your photos").Greeting(invite.PhotographerName)
            .Paragraph($"{ownerName} asks you to share your photos for {name} with DearMemory, who are making their keepsake. You do not need an account.")
            .Button("Upload photos", Path("/photographer-upload", "token", token))
            .Details(("Link works until", invite.ExpiresAt.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)))
            .Note("JPEG, PNG or WebP, up to 50 MB each. The link is private to you. If you did not expect this, you can ignore this email."), invite.OrderId);

    public async Task PhotographerUploadingAsync(string name, string photographer, string? email, string? fullName, Guid? orderId, CancellationToken token)
    {
        var subject = $"{photographer} is adding photos for {name}".ReplaceLineEndings(" ");
        if (string.IsNullOrWhiteSpace(email) || await SentThisHourAsync("Photographer photos", email, subject, token)) return;
        Queue("Photographer photos", email, subject, New()
            .Heading("Your photographer is adding photos").Greeting(fullName)
            .Paragraph($"{photographer} has started uploading photos for {name}. Look through them and tell us which ones need editing.")
            .Button("See the photos", Path("/login", "next", "/account"))
            .Note("We send this at most once an hour, however many photos arrive."), orderId);
    }

    public async Task PhotoChangesRequestedAsync(Photo photo, Order order, ApplicationUser designer, CancellationToken token)
    {
        var subject = $"Photo changes requested: {order.OrderNumber}";
        if (await SentThisHourAsync("Photo changes", designer.Email, subject, token)) return;
        Queue("Photo changes", designer.Email, subject, New()
            .Heading("A photo needs another edit").Greeting(designer.FullName)
            .Paragraph($"The customer looked at your edit of {photo.FileName} for order {order.OrderNumber} and asked for a change.")
            .Quote(photo.EditNote)
            .Button("Open the photo", Path("/login", "next", $"/photo-studio/{order.Id}?photo={photo.Id}"))
            .Note("We send this at most once an hour for each order. Other photos may be waiting too."), order.Id);
    }

    public async Task PhotoEditedByCustomerAsync(Order order, ApplicationUser designer, CancellationToken token)
    {
        var subject = $"The customer edited photos: {order.OrderNumber}";
        if (await SentThisHourAsync("Customer edits", designer.Email, subject, token)) return;
        Queue("Customer edits", designer.Email, subject, New()
            .Heading("The customer edited photos").Greeting(designer.FullName)
            .Paragraph($"The customer is editing photos for order {order.OrderNumber} themselves. Please use the newest version of each photo in your design.")
            .Button("Open the photos", Path("/login", "next", $"/photo-studio/{order.Id}"))
            .Note("We send this at most once an hour for each order."), order.Id);
    }

    public async Task PhotoEditedAsync(string name, string? email, string? fullName, Guid? orderId, CancellationToken token)
    {
        var subject = $"Your edited photos for {name}".ReplaceLineEndings(" ");
        if (string.IsNullOrWhiteSpace(email) || await SentThisHourAsync("Photos edited", email, subject, token)) return;
        Queue("Photos edited", email, subject, New()
            .Heading("Your photos are being edited").Greeting(fullName)
            .Paragraph($"Your designer has started saving edited photos for {name}. You can compare each one with your original and ask for a change.")
            .Button("See your photos", Path("/login", "next", "/account"))
            .Note("Your original photos are kept unchanged. We send this at most once an hour."), orderId);
    }

    public EmailMessage Test(string recipient) =>
        Queue("Test", recipient, "DearMemory email test", New()
            .Heading("Email is working")
            .Paragraph("This test was sent from the admin page through the same path as order emails.")
            .Note("If it landed in spam, mark it as not spam and check the SPF, DKIM and DMARC records of the sending domain."));
}
