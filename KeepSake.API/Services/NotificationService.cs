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
    /// <summary>A fresh private link to the order's page. Every order email carries one.</summary>
    private string OrderPage(Guid orderId) => Path("/track", "token", OrderAccess.NewLink(db, orderId));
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

    /// <summary>For someone who ordered without an account. The link proves the address is theirs, so using it also confirms it.</summary>
    public void SetPasswordForOrder(ApplicationUser user, Order order, string token) =>
        Queue("Set a password", user.Email, $"Set a password to approve your proofs: {order.OrderNumber}", New()
            .Heading("Set a password").Greeting(user.FullName)
            .Paragraph($"With a password you can see and approve your proofs for order {order.OrderNumber}, and find all your orders in one place. You sign in with this email address.")
            .Button("Set my password", $"/reset-password?invite=1&email={Uri.EscapeDataString(user.Email ?? "")}&token={Uri.EscapeDataString(token)}&next={Uri.EscapeDataString($"/order/{order.Id}")}")
            .Note("The link works for 24 hours. You can ask for a new one on your order page."), order.Id);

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
            .Paragraph($"We received order {order.OrderNumber}. Work begins once the deposit is paid. If you have already paid, your receipt follows separately."
                + (order.Items.Any(item => item.DesignKind != DesignKind.Copy) ? " You can already add your photos, or a Word document with photos and requests, and edit them on your order page." : ""))
            .Details([.. items, .. totals])
            .Button("Open your order", Path("/track", "token", trackingToken))
            .Note("Prices include VAT. Delivery is charged separately: we add it to the balance before you pay it. The link is private to your order."), order.Id);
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
        var (next, button) = order.Status switch
        {
            _ when !deposit => ("Your order is now paid in full and goes to print next.", "See your order"),
            OrderStatus.WaitingForContent => ("Next, send us your photos and text so we can start on your design.", "Send your photos and text"),
            OrderStatus.InDesign when OrderFlow.HasTravelBook(order) => ("Next, design your Travel Book and send it for print.", "Design your book"),
            _ => ("There is nothing for you to do now. We will email you when the balance is due, with the delivery cost.", "See your order")
        };
        (string, string?)[] rows =
        [
            ("Receipt", payment.Reference), ("Order", order.OrderNumber), ("Payment", deposit ? "50% deposit" : "Balance"),
            ("Amount paid", Money(payment.Amount, payment.Currency)), ("Balance remaining", Money(receipt.BalanceRemaining, payment.Currency))
        ];
        Queue("Payment receipt", order.CustomerEmail, $"Payment receipt for order {order.OrderNumber}", New()
            .LogoBanner("Payment receipt")
            .Heading("Payment received").Greeting(order.CustomerName)
            .Paragraph(deposit ? "Thank you. Your deposit is confirmed." : "Thank you. We received your balance.")
            .Paragraph(next)
            .Button(button, OrderPage(order.Id))
            .Receipt(receipt, deposit ? "50% deposit" : "Balance", LagosTime(receipt.PaidAt), value => Money(value, payment.Currency))
            .Details(("Order", order.OrderNumber), ("Receipt", payment.Reference), ("Event", order.EventName))
            .Note(deposit
                ? "Prices include VAT. Delivery is added to the balance. If you ordered without an account, you can set a password on your order page to see all your orders and approve proofs."
                : "Prices include VAT."), order.Id);
        await QueueForBusinessAsync("Payment alert", $"{(deposit ? "Deposit" : "Balance")} paid for {order.OrderNumber}", New()
            .Heading(deposit ? "Deposit paid" : "Balance paid")
            .Paragraph(deposit ? OrderFlow.HasDesigner(order) ? "The customer is asked for their photos and text next." : OrderFlow.HasTravelBook(order) ? "The customer designs this Travel Book themselves." : "This is a guest’s copy of an approved design. Add the delivery cost and request the balance." : "This order is paid in full and ready to print.")
            .Details([("Customer", order.CustomerName), .. rows]).Button("Open admin", "/admin"), token, order.Id);
    }

    /// <summary>The emails an admin's button sends. Other steps have their own email, such as the receipt or the proof.</summary>
    public void OrderStatusChanged(Order order)
    {
        var (subject, heading, message) = order.Status switch
        {
            OrderStatus.Printing => ("is being printed", "Your keepsake is being printed", "Printing has started. We will email you when your order is on its way."),
            OrderStatus.Sent => ("is on its way", "Your keepsake is on its way", "Your order has left us and is on its way to your delivery address."),
            OrderStatus.Completed => ("is complete", "Your order is complete", "Your keepsake is finished and delivered. We hope you love it."),
            OrderStatus.Cancelled => ("was cancelled", "Your order was cancelled", "This order has been cancelled. Reply to this email if you have questions about it or about a payment."),
            _ => throw new ArgumentOutOfRangeException(nameof(order), order.Status, "This step has no email of its own.")
        };
        Queue("Order update", order.CustomerEmail, $"Order {order.OrderNumber} {subject}", New()
            .Heading(heading).Greeting(order.CustomerName).Paragraph(message)
            .Details(("Order", order.OrderNumber), ("Delivery address", order.Status == OrderStatus.Sent
                ? string.Join(", ", new[] { order.DeliveryAddress, order.DeliveryCity, order.DeliveryState, order.DeliveryCountry }.Where(part => !string.IsNullOrWhiteSpace(part))) : null))
            .Button("See your order", OrderPage(order.Id)), order.Id);
    }

    public void BalanceRequested(Order order) =>
        Queue("Balance due", order.CustomerEmail, $"Your balance is due: {order.OrderNumber}", New()
            .Heading("Your balance is due").Greeting(order.CustomerName)
            .Paragraph(OrderFlow.HasDesigner(order) || OrderFlow.HasTravelBook(order)
                ? "Your design is final. Pay the balance and your keepsake goes to print."
                : "Pay the balance and your copy goes to print.")
            .Details(("Balance for your products", Money(order.BalanceAmount)), ("Delivery", Money(order.DeliveryCost ?? 0)), ("To pay now", Money(OrderFlow.BalanceToPay(order))))
            .Button("Pay the balance", OrderPage(order.Id)), order.Id);

    /// <summary>For someone who lost their emails and asked with their order number and address.</summary>
    public void OrderLinkRequested(Order order) =>
        Queue("Order link", order.CustomerEmail, $"Your order {order.OrderNumber}", New()
            .Heading("Here is your order").Greeting(order.CustomerName)
            .Paragraph("You asked for a link to your order. It opens your order page without signing in.")
            .Button("Open your order", OrderPage(order.Id))
            .Note("The link is private to your order. If you did not ask for it, you can ignore this email."), order.Id);

    public async Task ContentSentAsync(Order order, ApplicationUser? designer, CancellationToken token)
    {
        var subject = $"Photos and text are in: {order.OrderNumber}";
        var template = New().Heading("The customer has sent everything").Greeting(designer?.FullName)
            .Paragraph($"{order.CustomerName} has sent the photos and text for order {order.OrderNumber}. {(designer is null ? "Choose a designer to start." : "You can start on the design.")}")
            .Details([("Event", order.EventName), .. order.Items.Select(item => (item.ProductName, (string?)$"× {item.Quantity}"))]);
        if (designer is null) await QueueForBusinessAsync("Content sent", subject, template.Button("Open admin", "/admin"), token, order.Id);
        else Queue("Content sent", designer.Email, subject, template.Button("Open your workspace", Path("/login", "next", "/designer")), order.Id);
    }

    public async Task EnquiryReceivedAsync(Enquiry enquiry, CancellationToken token)
    {
        var quote = enquiry.Kind == EnquiryKind.Quote;
        await QueueForBusinessAsync("Enquiry", quote ? $"Quote request from {enquiry.Name}" : $"Question from {enquiry.Name}", New()
            .Heading(quote ? "Someone asks for a quote" : "Someone has a question")
            .Details(("Name", enquiry.Name), ("Email", enquiry.Email), ("Phone", enquiry.Phone), ("Product", enquiry.ProductName), ("Quantity", enquiry.Quantity?.ToString(CultureInfo.InvariantCulture)))
            .Quote(enquiry.Message).Button("Open admin", "/admin"), token);
        Queue("Enquiry received", enquiry.Email, quote ? "We received your quote request" : "We received your question", New()
            .Heading(quote ? "Thank you for your request" : "Thank you for your question").Greeting(enquiry.Name)
            .Paragraph("We have your message and will answer by email.")
            .Details(("Product", enquiry.ProductName), ("Quantity", enquiry.Quantity?.ToString(CultureInfo.InvariantCulture))));
    }

    // Design and proofs

    public void DesignerAssigned(Order order, ApplicationUser designer) =>
        Queue("Design job assigned", designer.Email, $"New design job: {order.OrderNumber}", New()
            .Heading("You have a new design job").Greeting(designer.FullName)
            .Paragraph(order.Status == OrderStatus.WaitingForContent
                ? "An order has been assigned to you. The customer is still sending their photos and text. We will email you when they say they are done."
                : "An order has been assigned to you. Upload a proof of each product when its design is ready for the customer to review.")
            .Details([("Order", order.OrderNumber), ("Event", order.EventName), ("Event date", order.EventDate?.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)),
                .. order.Items.Where(item => item.DesignKind == DesignKind.Designer).Select(item => (item.ProductName, (string?)$"× {item.Quantity}"))])
            .Button("Open your workspace", Path("/login", "next", "/designer")), order.Id);

    public void ProofReady(Order order, OrderItem item, Proof proof) =>
        Queue("Proof ready", order.CustomerEmail, $"Your {item.ProductName} proof is ready to review: {order.OrderNumber}", New()
            .Heading("Your proof is ready").Greeting(order.CustomerName)
            .Paragraph($"Proof {proof.RevisionNumber} of your {item.ProductName} for order {order.OrderNumber} is ready. Check names, spellings, dates and photos, then approve it or ask for changes.")
            .Quote(proof.DesignerNote)
            .Button("Review your proof", OrderPage(order.Id))
            .Note("Approving needs a password, so nobody else can do it for you. If you do not have one yet, your order page helps you set it."), order.Id);

    public async Task ProofDecidedAsync(Order order, OrderItem item, Proof proof, ApplicationUser? designer, CancellationToken token)
    {
        var approved = proof.Status == ProofStatus.Approved;
        var kind = approved ? "Proof approved" : "Changes requested";
        var subject = approved ? $"Proof approved: {order.OrderNumber}" : $"Changes requested: {order.OrderNumber}";
        EmailTemplate Build(string? name, string label, string path) => New().Heading(kind).Greeting(name)
            .Paragraph(approved
                ? $"The customer approved proof {proof.RevisionNumber} of the {item.ProductName} for order {order.OrderNumber}."
                : $"The customer asked for changes to proof {proof.RevisionNumber} of the {item.ProductName} for order {order.OrderNumber}.")
            .Quote(proof.GeneralComment).Button(label, path);
        if (designer is not null)
            Queue(kind, designer.Email, subject, Build(designer.FullName, "Open your workspace", Path("/login", "next", "/designer")), order.Id);
        await QueueForBusinessAsync(kind, subject, Build(null, "Open admin", "/admin"), token, order.Id);
        if (approved)
            Queue("Approval confirmed", order.CustomerEmail, $"You approved your proof: {order.OrderNumber}", New()
                .Heading("Thank you for approving your proof").Greeting(order.CustomerName)
                .Paragraph($"You approved proof {proof.RevisionNumber} of your {item.ProductName} for order {order.OrderNumber}. It will be printed exactly as shown.")
                .Paragraph(order.Status switch
                {
                    OrderStatus.BalanceDue => "Next, we add the delivery cost and email you the balance to pay. Then it goes to print.",
                    OrderStatus.ReadyToPrint => "Your balance is already paid, so it goes to print next.",
                    _ => "We will email you when the other products in this order need you."
                })
                .Button("See your order", OrderPage(order.Id))
                .Note("If you spot a mistake, reply to this email straight away."), order.Id);
    }

    public async Task TravelBookSubmittedAsync(Order order, TravelBook book, CancellationToken token)
    {
        Queue("Travel Book submitted", order.CustomerEmail, $"We received your Travel Book design: {order.OrderNumber}", New()
            .Heading("Your Travel Book is with us").Greeting(order.CustomerName)
            .Paragraph($"\"{book.Title}\" has been sent for print. The design is now locked, and you can still download the digital PDF from the editor.")
            .Paragraph(order.Status == OrderStatus.BalanceDue ? "Next, we add the delivery cost and email you the balance to pay." : "We will email you about the next step.")
            .Details(("Order", order.OrderNumber), ("Pages", book.PageCount.ToString(CultureInfo.InvariantCulture)))
            .Button("See your order", OrderPage(order.Id)), order.Id);
        await QueueForBusinessAsync("Travel Book alert", $"Travel Book ready for print review: {order.OrderNumber}", New()
            .Heading("A Travel Book was submitted")
            .Details(("Order", order.OrderNumber), ("Customer", order.CustomerName), ("Title", book.Title), ("Pages", book.PageCount.ToString(CultureInfo.InvariantCulture)))
            .Button("Open the print queue", "/admin"), token, order.Id);
    }

    public void TravelBookReopened(Order order, TravelBook book) =>
        Queue("Travel Book reopened", order.CustomerEmail, $"You can edit your Travel Book again: {order.OrderNumber}", New()
            .Heading("Your Travel Book is open again").Greeting(order.CustomerName)
            .Paragraph($"We have unlocked \"{book.Title}\" so you can make changes. Send it for print again when you are done.")
            .Button("Open your order", OrderPage(order.Id)), order.Id);

    // Events

    public void EventPublished(Event item, ApplicationUser owner) =>
        Queue("Event page live", owner.Email, $"The guest page for {item.Name} is live", New()
            .Heading("Your guest page is live").Greeting(owner.FullName)
            .Paragraph($"Guests can now visit the page for {item.Name} and share their photos. They can order copies once you have approved your own design. Your account has a QR code you can print or share.")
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
            .Button("Review photos", Path("/login", "next", "/account?tab=events"))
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
        if (designer is null) template.Paragraph("No designer is assigned yet. You will get another email when the customer says they have sent everything.").Button("Open admin", "/admin");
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
            .Button("See the photos", orderId is { } id ? OrderPage(id) : Path("/login", "next", "/account"))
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
            .Button("See your photos", orderId is { } id ? OrderPage(id) : Path("/login", "next", "/account"))
            .Note("Your original photos are kept unchanged. We send this at most once an hour."), orderId);
    }

    public EmailMessage Test(string recipient) =>
        Queue("Test", recipient, "DearMemory email test", New()
            .Heading("Email is working")
            .Paragraph("This test was sent from the admin page through the same path as order emails.")
            .Note("If it landed in spam, mark it as not spam and check the SPF, DKIM and DMARC records of the sending domain."));
}
