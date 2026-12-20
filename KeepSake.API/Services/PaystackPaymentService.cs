using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeepSake.API.Services;

public sealed record PaystackInitialization(string AuthorizationUrl, string Reference);
public sealed record PaystackVerification(string Reference, string Status, long Amount, string Currency, string? GatewayResponse);

public sealed class PaystackPaymentService(HttpClient httpClient, IConfiguration configuration)
{
    private string? SecretKey => configuration["Paystack:SecretKey"];
    public string Currency => configuration["Paystack:Currency"] ?? "NGN";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SecretKey);

    public async Task<PaystackInitialization> InitializeAsync(
        string email,
        decimal amount,
        string reference,
        string? callbackUrl,
        object metadata,
        CancellationToken cancellationToken)
    {
        var key = SecretKey;
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Paystack is not configured. Set Paystack:SecretKey before accepting payments.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.paystack.co/transaction/initialize");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new
        {
            email,
            amount = checked((long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero)),
            currency = Currency,
            reference,
            callback_url = callbackUrl,
            metadata
        }, options: new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!response.IsSuccessStatusCode || !document.RootElement.TryGetProperty("status", out var success) || !success.GetBoolean())
            throw new HttpRequestException("Paystack could not initialize this payment.");

        var data = document.RootElement.GetProperty("data");
        return new PaystackInitialization(data.GetProperty("authorization_url").GetString()!, data.GetProperty("reference").GetString()!);
    }

    public async Task<PaystackVerification> VerifyAsync(string reference, CancellationToken cancellationToken)
    {
        var key = SecretKey;
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Paystack is not configured. Set Paystack:SecretKey before accepting payments.");

        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.paystack.co/transaction/verify/{Uri.EscapeDataString(reference)}");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!response.IsSuccessStatusCode || !document.RootElement.TryGetProperty("status", out var success) || !success.GetBoolean())
            throw new HttpRequestException("Paystack could not verify this payment.");

        var data = document.RootElement.GetProperty("data");
        return new PaystackVerification(
            data.GetProperty("reference").GetString()!,
            data.GetProperty("status").GetString()!,
            data.GetProperty("amount").GetInt64(),
            data.GetProperty("currency").GetString()!,
            data.TryGetProperty("gateway_response", out var gateway) ? gateway.GetString() : null);
    }

    public bool VerifyWebhookSignature(string body, string? signature)
    {
        var key = SecretKey;
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(signature)) return false;
        var expected = Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        var suppliedBytes = Encoding.UTF8.GetBytes(signature);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return suppliedBytes.Length == expectedBytes.Length && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
    }
}
