using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    KeepSakeDbContext db,
    NotificationService notifications,
    JwtSigningKey signingKey,
    IConfiguration configuration) : ControllerBase
{
    public sealed record RegisterRequest(string FullName, string Email, string Password, string Role = "Owner");
    public sealed record LoginRequest(string Email, string Password);
    public sealed record AuthResponse(string Token, DateTime ExpiresAt, string UserId, string Email, string[] Roles, string FullName, bool EmailConfirmed);
    public sealed record ForgotPasswordRequest(string Email);
    public sealed record ResetPasswordRequest(string Email, string Token, string Password);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record VerifyEmailRequest(string UserId, string Token);

    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting("account")]
    [ProducesResponseType<AuthResponse>(201)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        // Staff access is only ever granted by an admin.
        if (request.Role is not ("Owner" or "Guest")) return BadRequest("Role must be Owner or Guest.");
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 200) return BadRequest("Enter your name.");
        if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Length > 254 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email)) return BadRequest("Enter a valid email address.");
        if (await users.FindByEmailAsync(request.Email.Trim()) is { } known && !await users.HasPasswordAsync(known))
        {
            // An order or an admin already added this address. Only its inbox may choose the password.
            notifications.Invitation(known, (await users.GetRolesAsync(known)).FirstOrDefault() ?? "Owner", await users.GeneratePasswordResetTokenAsync(known));
            await db.SaveChangesAsync();
            return Conflict("We already know this email address. We have sent it a link to set your password.");
        }
        var user = new ApplicationUser { FullName = request.FullName.Trim(), Email = request.Email.Trim(), UserName = request.Email.Trim() };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded) return BadRequest(string.Join(" ", result.Errors.Where(x => x.Code != "DuplicateUserName" || result.Errors.Count() == 1).Select(x => x.Description)));
        await users.AddToRoleAsync(user, request.Role);
        notifications.Welcome(user, await users.GenerateEmailConfirmationTokenAsync(user));
        await db.SaveChangesAsync();
        return await IssueToken(user);
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("account")]
    [ProducesResponseType<AuthResponse>(200)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || !await users.CheckPasswordAsync(user, request.Password)) return Unauthorized("Invalid email or password.");
        if (user.EmailConfirmed) await LinkGuestOrdersAsync(user, cancellationToken);
        return await IssueToken(user);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded) return Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Unable to revoke this session.");
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        return Ok(new { user.Id, user.FullName, user.Email, user.EmailConfirmed, roles = await users.GetRolesAsync(user) });
    }

    /// <summary>Confirms an email address and moves earlier guest orders placed with it into the account.</summary>
    [AllowAnonymous]
    [HttpPost("verify-email")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId);
        if (user is null) return BadRequest("This confirmation link is not valid. Sign in to request a new one.");
        if (!user.EmailConfirmed)
        {
            var result = await users.ConfirmEmailAsync(user, request.Token);
            if (!result.Succeeded) return BadRequest("This confirmation link has expired or was already used. Sign in to request a new one.");
        }
        var linked = await LinkGuestOrdersAsync(user, cancellationToken);
        return Ok(new { confirmed = true, linkedOrders = linked });
    }

    /// <summary>Only a confirmed address proves that earlier guest orders belong to this person.</summary>
    private async Task<int> LinkGuestOrdersAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var email = user.Email!.ToLower();
        return await db.Orders.Where(order => order.CustomerId == "" && order.CustomerEmail.ToLower() == email)
            .ExecuteUpdateAsync(update => update.SetProperty(order => order.CustomerId, user.Id), cancellationToken);
    }

    [Authorize]
    [HttpPost("resend-verification")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> ResendVerification()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (!user.EmailConfirmed)
        {
            notifications.ConfirmEmail(user, await users.GenerateEmailConfirmationTokenAsync(user));
            await db.SaveChangesAsync();
        }
        return Ok(new { message = "Check your email for the confirmation link." });
    }

    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request)
    {
        var user = string.IsNullOrWhiteSpace(request.Email) ? null : await users.FindByEmailAsync(request.Email.Trim());
        if (user is not null)
        {
            notifications.PasswordReset(user, await users.GeneratePasswordResetTokenAsync(user));
            await db.SaveChangesAsync();
        }
        // The same answer either way, so nobody can use this to discover who has an account.
        return Ok(new { message = "If that address has an account, a reset link is on its way." });
    }

    [AllowAnonymous]
    [HttpPost("reset-password")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email ?? "");
        if (user is null) return BadRequest("This reset link is not valid. Request a new one.");
        var firstPassword = !await users.HasPasswordAsync(user);
        var result = await users.ResetPasswordAsync(user, request.Token ?? "", request.Password ?? "");
        if (!result.Succeeded)
            return BadRequest(result.Errors.Any(error => error.Code == "InvalidToken")
                ? "This reset link has expired or was already used. Request a new one."
                : string.Join(" ", result.Errors.Select(error => error.Description)));
        // The link only went to their inbox, so using it confirms the address.
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await LinkGuestOrdersAsync(user, cancellationToken);
        if (firstPassword) return Ok(new { message = "Your password is set. You can sign in now." });
        notifications.PasswordChanged(user);
        await db.SaveChangesAsync();
        return Ok(new { message = "Your password was changed. You can sign in now." });
    }

    [Authorize]
    [HttpPost("change-password")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword ?? "", request.NewPassword ?? "");
        if (!result.Succeeded) return BadRequest(string.Join(" ", result.Errors.Select(error => error.Description)));
        notifications.PasswordChanged(user);
        await db.SaveChangesAsync();
        return await IssueToken(user);
    }

    private async Task<IActionResult> IssueToken(ApplicationUser user)
    {
        var roles = await users.GetRolesAsync(user);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? ""),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.FullName),
            new("AspNet.Identity.SecurityStamp", user.SecurityStamp ?? "")
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var expires = DateTime.UtcNow.AddMinutes(configuration.GetValue<int>("Jwt:ExpiresMinutes", 120));
        var token = new JwtSecurityToken(
            configuration["Jwt:Issuer"] ?? "KeepSake.Api",
            configuration["Jwt:Audience"] ?? "KeepSake.Client",
            claims,
            expires: expires,
            signingCredentials: new SigningCredentials(signingKey.Key, SecurityAlgorithms.HmacSha256));
        return Ok(new AuthResponse(new JwtSecurityTokenHandler().WriteToken(token), expires, user.Id, user.Email ?? "", roles.ToArray(), user.FullName, user.EmailConfirmed));
    }
}
