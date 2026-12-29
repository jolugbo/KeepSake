using KeepSake.Domain;
using Microsoft.AspNetCore.Identity;

namespace KeepSake.API.Services;

/// <summary>Turns someone who ordered without an account into an account holder, through a link sent to their own inbox.</summary>
public sealed class CustomerAccounts(UserManager<ApplicationUser> users, NotificationService notifications)
{
    private async Task<ApplicationUser?> FindAsync(Order order) => order.CustomerId.Length > 0
        ? await users.FindByIdAsync(order.CustomerId)
        : await users.FindByEmailAsync(order.CustomerEmail);

    /// <summary>True when the customer can sign in and find this order there.</summary>
    public async Task<bool> CanSignInAsync(Order order) =>
        await FindAsync(order) is { EmailConfirmed: true } user && await users.HasPasswordAsync(user);

    /// <summary>
    /// Emails a link to set a password. Using it also confirms the address and adds earlier orders to the account.
    /// Returns null when the customer already has a working account. The email is stored by the caller's SaveChanges.
    /// </summary>
    public async Task<string?> SendPasswordLinkAsync(Order order)
    {
        var user = await FindAsync(order) ?? await AddAsync(order.CustomerName, order.CustomerEmail);
        if (user.EmailConfirmed && await users.HasPasswordAsync(user)) return null;
        notifications.SetPasswordForOrder(user, order, await users.GeneratePasswordResetTokenAsync(user));
        return user.Email;
    }

    /// <summary>The account that will own an event made from this order, or why there is none. New accounts have no password yet.</summary>
    public async Task<(ApplicationUser? Owner, string? Error)> OwnerForAsync(Order order)
    {
        var user = await FindAsync(order);
        if (user is null)
        {
            user = await AddAsync(order.CustomerName, order.CustomerEmail);
            notifications.SetPasswordForOrder(user, order, await users.GeneratePasswordResetTokenAsync(user));
        }
        else if (!user.EmailConfirmed && await users.HasPasswordAsync(user))
            return (null, $"{user.Email} has an account but has not confirmed the address yet. Ask the customer to confirm it first, so the event goes to the right person.");
        return (user, null);
    }

    private async Task<ApplicationUser> AddAsync(string name, string email)
    {
        var user = new ApplicationUser { FullName = name, Email = email, UserName = email };
        var created = await users.CreateAsync(user);
        if (created.Succeeded) created = await users.AddToRoleAsync(user, "Owner");
        return created.Succeeded ? user : throw new InvalidOperationException(string.Join(" ", created.Errors.Select(error => error.Description)));
    }
}
