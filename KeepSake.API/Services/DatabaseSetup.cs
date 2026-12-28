using KeepSake.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KeepSake.API.Services;

/// <summary>Creates the first administrator, and empties the local test database on request.</summary>
public static class DatabaseSetup
{
    public const string ResetArgument = "--reset-database";

    /// <summary>Deletes the whole database. Migrations and starting data are applied again right after.</summary>
    public static async Task ResetAsync(KeepSakeDbContext db, IHostEnvironment environment)
    {
        var target = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        if (!environment.IsDevelopment() || target.Host is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException(
                $"{ResetArgument} only works in Development on a database on this computer. Nothing was deleted from {target.Database} on {target.Host}.");
        Serilog.Log.Warning("Deleting database {Database} on {Host}:{Port}", target.Database, target.Host, target.Port);
        await db.Database.EnsureDeletedAsync();
    }

    /// <summary>
    /// Adds the first SuperAdmin from SeedAdmin:Email and SeedAdmin:Password. Does nothing once a SuperAdmin exists,
    /// so a password changed later is never put back.
    /// </summary>
    public static async Task SeedAdminAsync(UserManager<ApplicationUser> users, IConfiguration configuration)
    {
        var email = configuration["SeedAdmin:Email"]?.Trim();
        var password = configuration["SeedAdmin:Password"];
        if ((await users.GetUsersInRoleAsync("SuperAdmin")).Count > 0) return;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            Serilog.Log.Warning("There is no SuperAdmin yet. Set SeedAdmin:Email and SeedAdmin:Password in user secrets and restart.");
            return;
        }
        if (await users.FindByEmailAsync(email) is not null)
        {
            Serilog.Log.Warning("The SeedAdmin email already belongs to an account without the SuperAdmin role, so it was left as it is.");
            return;
        }
        var admin = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = configuration["SeedAdmin:FullName"] ?? "System Admin" };
        var created = await users.CreateAsync(admin, password);
        if (created.Succeeded) created = await users.AddToRoleAsync(admin, "SuperAdmin");
        if (!created.Succeeded)
            throw new InvalidOperationException($"The first SuperAdmin could not be created: {string.Join(" ", created.Errors.Select(error => error.Description))}");
        Serilog.Log.Information("The first SuperAdmin was created.");
    }
}
