using System.Net;
using System.Text;

namespace KeepSake.API.Services;

public sealed record RenderedEmail(string Html, string Text);

/// <summary>
/// Builds the HTML and plain-text versions of an email from the same content,
/// so every message shares the DearMemory layout. All text is HTML-encoded here.
/// </summary>
public sealed class EmailTemplate(string baseUrl)
{
    private const string Navy = "#1F2A4D", Plum = "#8A3F7A", Ink = "#121A33", Ash = "#5B6378", Lilac = "#F4EEF3", Orchid = "#C894BC";
    private const string Line = "#e6dfe6", Sans = "Arial,Helvetica,sans-serif";
    private readonly StringBuilder html = new();
    private readonly StringBuilder text = new();
    private string preview = "";
    private string? bannerTitle;

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    public EmailTemplate Heading(string value)
    {
        html.Append($"<h1 style=\"margin:0 0 18px;font:700 26px/1.25 Georgia,'Times New Roman',serif;color:{Navy}\">{E(value)}</h1>");
        text.AppendLine(value).AppendLine(new string('-', Math.Min(value.Length, 60))).AppendLine();
        return this;
    }

    public EmailTemplate Greeting(string? name) =>
        Paragraph(string.IsNullOrWhiteSpace(name) ? "Hello," : $"Hello {name.Trim()},");

    public EmailTemplate Paragraph(string value)
    {
        if (preview.Length == 0 && !value.StartsWith("Hello", StringComparison.Ordinal)) preview = value;
        html.Append($"<p style=\"margin:0 0 16px;font:400 16px/1.6 Arial,Helvetica,sans-serif;color:{Ink}\">{E(value).Replace("\n", "<br>")}</p>");
        text.AppendLine(value).AppendLine();
        return this;
    }

    public EmailTemplate Details(params (string Label, string? Value)[] rows)
    {
        var shown = rows.Where(row => !string.IsNullOrWhiteSpace(row.Value)).ToArray();
        if (shown.Length == 0) return this;
        html.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:4px 0 22px;background:{Lilac};border-radius:6px\">");
        foreach (var (label, value) in shown)
        {
            html.Append($"<tr><td style=\"padding:10px 16px;font:400 14px/1.5 Arial,Helvetica,sans-serif;color:{Ash};vertical-align:top\">{E(label)}</td>");
            html.Append($"<td align=\"right\" style=\"padding:10px 16px;font:700 14px/1.5 Arial,Helvetica,sans-serif;color:{Ink};vertical-align:top;word-break:break-word\">{E(value)}</td></tr>");
            text.AppendLine($"{label}: {value}");
        }
        html.Append("</table>");
        text.AppendLine();
        return this;
    }

    /// <summary>Puts the DearMemory logo on a navy band at the top. The logo travels inside the email.</summary>
    public EmailTemplate LogoBanner(string title)
    {
        bannerTitle = title;
        return this;
    }

    /// <summary>The amount paid, what it was for and what is left to pay.</summary>
    public EmailTemplate Receipt(PaymentReceipt receipt, string paymentName, string paidAt, Func<decimal, string> money)
    {
        html.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:6px 0 24px;background:{Lilac};border-left:4px solid {Plum}\"><tr><td style=\"padding:20px 22px\">");
        html.Append($"<p style=\"margin:0 0 6px;font:400 14px/1.4 {Sans};color:{Ash}\">{E(paymentName)} paid</p>");
        html.Append($"<p style=\"margin:0 0 6px;font:700 32px/1.2 {Sans};color:{Navy}\">{E(money(receipt.Amount))}</p>");
        html.Append($"<p style=\"margin:0;font:400 14px/1.4 {Sans};color:{Ash}\">{E(paidAt)}</p></td></tr></table>");
        text.AppendLine($"{paymentName} paid: {money(receipt.Amount)}").AppendLine(paidAt).AppendLine();

        html.Append($"<p style=\"margin:0 0 4px;font:700 18px/1.3 Georgia,'Times New Roman',serif;color:{Navy}\">Your order</p>");
        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 24px\">");
        foreach (var item in receipt.Items)
        {
            var detail = string.IsNullOrWhiteSpace(item.Option) ? $"Quantity {item.Quantity}" : $"{item.Option}, quantity {item.Quantity}";
            Row($"{E(item.Name)}<br><span style=\"font-weight:400;font-size:13px;color:{Ash}\">{E(detail)}</span>", money(item.LineTotal), Ink, 700, $"1px solid {Line}");
            text.AppendLine($"{item.Name} ({detail}): {money(item.LineTotal)}");
        }
        void Total(string label, string value, bool strong = false)
        {
            Row(E(label), value, strong ? Navy : Ash, strong ? 700 : 400, strong ? $"2px solid {Navy}" : "0");
            text.AppendLine($"{label}: {value}");
        }
        if (receipt.DiscountAmount > 0) Total("Event discount", $"-{money(receipt.DiscountAmount)}");
        if (receipt.DeliveryCost is { } delivery) Total("Delivery", money(delivery));
        Total("Order total", money(receipt.OrderTotal));
        if (receipt.PaidEarlier > 0) Total("Paid earlier", $"-{money(receipt.PaidEarlier)}");
        Total("This payment", $"-{money(receipt.Amount)}");
        Total("Balance remaining", money(receipt.BalanceRemaining), strong: true);
        html.Append("</table>");
        text.AppendLine();
        return this;

        void Row(string labelHtml, string value, string color, int weight, string border)
        {
            var cell = $"padding:11px 0;border-top:{border};font:{weight} 15px/1.5 {Sans};color:{color};vertical-align:top";
            html.Append($"<tr><td style=\"{cell}\">{labelHtml}</td><td align=\"right\" style=\"{cell};padding-left:16px;white-space:nowrap\">{E(value)}</td></tr>");
        }
    }

    public EmailTemplate Quote(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return this;
        html.Append($"<p style=\"margin:0 0 18px;padding:12px 16px;border-left:3px solid {Plum};background:{Lilac};font:400 15px/1.6 Arial,Helvetica,sans-serif;color:{Ink}\">{E(value).Replace("\n", "<br>")}</p>");
        text.AppendLine($"\"{value}\"").AppendLine();
        return this;
    }

    public EmailTemplate Button(string label, string path)
    {
        if (LinksArePublic(baseUrl))
        {
            var url = baseUrl + path;
            html.Append($"<p style=\"margin:6px 0 22px\"><a href=\"{E(url)}\" style=\"display:inline-block;padding:13px 24px;background:{Plum};border-radius:4px;color:#ffffff;font:700 15px/1 Arial,Helvetica,sans-serif;text-decoration:none\">{E(label)}</a></p>");
            text.AppendLine($"{label}: {url}").AppendLine();
        }
        else
        {
            // Mail providers treat links to localhost as suspicious, and nobody else can open them.
            html.Append($"<p style=\"margin:0 0 6px;font:700 14px/1.5 Arial,Helvetica,sans-serif;color:{Ink}\">{E(label)}</p><p style=\"margin:0 0 20px;font:400 13px/1.6 'Courier New',monospace;color:{Ash};word-break:break-all\">{E(path)}</p>");
            text.AppendLine($"{label} (add this to your site address): {path}").AppendLine();
        }
        return this;
    }

    public EmailTemplate Note(string value)
    {
        html.Append($"<p style=\"margin:0 0 14px;font:400 13px/1.6 Arial,Helvetica,sans-serif;color:{Ash}\">{E(value)}</p>");
        text.AppendLine(value).AppendLine();
        return this;
    }

    public RenderedEmail Render()
    {
        const string footer = "You received this email because of an order, account or event on DearMemory.";
        var header = bannerTitle is null
            ? $"<tr><td style=\"padding:24px 32px;border-bottom:1px solid {Line};font:700 24px/1 Georgia,'Times New Roman',serif;color:{Navy}\">Dear<span style=\"color:{Plum}\">Memory</span></td></tr>"
            : $"<tr><td bgcolor=\"{Navy}\" style=\"padding:18px 32px;background:{Navy};border-radius:8px 8px 0 0\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>" +
              $"<td><img src=\"cid:{EmailLogo.ContentId}\" width=\"140\" alt=\"DearMemory\" style=\"display:block;width:140px;height:auto;border:0;font:700 22px/1.2 Georgia,'Times New Roman',serif;color:#ffffff\"></td>" +
              $"<td align=\"right\" style=\"font:400 15px/1.4 {Sans};color:{Orchid}\">{E(bannerTitle)}</td></tr></table></td></tr>";
        var page = $"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>DearMemory</title></head>
            <body style="margin:0;padding:0;background:{Lilac}">
            <div style="display:none;max-height:0;overflow:hidden">{E(preview.Length > 120 ? preview[..120] : preview)}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:{Lilac}"><tr><td align="center" style="padding:28px 14px">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border-radius:8px">
            {header}
            <tr><td style="padding:32px 32px 18px">{html}</td></tr>
            <tr><td style="padding:18px 32px 26px;border-top:1px solid #e6dfe6;font:400 12px/1.6 Arial,Helvetica,sans-serif;color:{Ash}">{footer}</td></tr>
            </table></td></tr></table></body></html>
            """;
        return new RenderedEmail(page, $"DearMemory\n\n{text.ToString().TrimEnd()}\n\n--\n{footer}\n".Replace("\r\n", "\n"));
    }

    public static bool LinksArePublic(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsLoopback && uri.Host.Contains('.');
}

/// <summary>The logo shown at the top of receipts. It is attached to the email, because an image on a private address would not load.</summary>
public static class EmailLogo
{
    public const string ContentId = "dearmemory-logo";
    private static readonly Lazy<byte[]> Image = new(() =>
    {
        using var stream = typeof(EmailLogo).Assembly.GetManifestResourceStream("dearmemory-logo-email.png")
            ?? throw new InvalidOperationException("The email logo is missing from the build.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    });

    public static void AttachIfUsed(MimeKit.BodyBuilder body)
    {
        if (body.HtmlBody?.Contains($"cid:{ContentId}", StringComparison.Ordinal) != true) return;
        body.LinkedResources.Add("dearmemory-logo.png", Image.Value, new MimeKit.ContentType("image", "png")).ContentId = ContentId;
    }
}
