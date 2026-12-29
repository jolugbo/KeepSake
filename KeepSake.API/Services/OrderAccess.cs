using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using KeepSake.Domain;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Services;

/// <summary>
/// Decides who may open an order as its customer: the signed-in customer, or someone with one of the order's private links.
/// The website sends the link's token in the X-Order-Token header, so it stays out of request logs.
/// </summary>
public sealed class OrderAccess(KeepSakeDbContext db, IHttpContextAccessor http)
{
    public const string Header = "X-Order-Token";
    public const int TokenLength = 64;
    private ClaimsPrincipal? User => http.HttpContext?.User;
    private string UserId => User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>Makes a new private link. It is stored by the caller's SaveChanges, and the token cannot be read again later.</summary>
    public static string NewLink(KeepSakeDbContext db, Guid orderId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenLength / 2)).ToLowerInvariant();
        db.OrderLinks.Add(new OrderLink { OrderId = orderId, TokenHash = Hash(token) });
        return token;
    }

    public async Task<Guid?> FindOrderIdAsync(string? token, CancellationToken cancellationToken)
    {
        token = token?.Trim();
        if (token?.Length != TokenLength) return null;
        var hash = Hash(token);
        // Orders placed before links had their own table keep their first link on the order itself.
        return await db.OrderLinks.Where(link => link.TokenHash == hash).Select(link => (Guid?)link.OrderId).FirstOrDefaultAsync(cancellationToken)
            ?? await db.Orders.Where(order => order.TrackingTokenHash == hash).Select(order => (Guid?)order.Id).FirstOrDefaultAsync(cancellationToken);
    }

    public bool IsCustomer(Order order) => order.CustomerId.Length > 0 && order.CustomerId == UserId;

    /// <summary>True for the signed-in customer and for a private link. Without a token, the request's header is used.</summary>
    public async Task<bool> CanOpenAsync(Order order, CancellationToken cancellationToken, string? token = null) =>
        IsCustomer(order) || await FindOrderIdAsync(token ?? http.HttpContext?.Request.Headers[Header].FirstOrDefault(), cancellationToken) == order.Id;
}
