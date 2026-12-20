using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    IConfiguration configuration) : ControllerBase
{
    public sealed record RegisterRequest(string FullName, string Email, string Password, string Role = "Owner");
    public sealed record LoginRequest(string Email, string Password);
    public sealed record AuthResponse(string Token, DateTime ExpiresAt, string UserId, string Email, string[] Roles);

    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType<AuthResponse>(201)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        if (request.Role is not ("Owner" or "Guest" or "Designer")) return BadRequest("Role must be Owner, Guest or Designer.");
        var user = new ApplicationUser { FullName = request.FullName, Email = request.Email, UserName = request.Email };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded) return BadRequest(result.Errors.Select(x => x.Description));
        await users.AddToRoleAsync(user, request.Role);
        return await IssueToken(user);
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<AuthResponse>(200)]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || !await users.CheckPasswordAsync(user, request.Password)) return Unauthorized("Invalid email or password.");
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
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(
            configuration["Jwt:Key"] ?? "KeepSake-Development-Key-Change-In-Production-2026"));
        var expires = DateTime.UtcNow.AddMinutes(configuration.GetValue<int>("Jwt:ExpiresMinutes", 120));
        var token = new JwtSecurityToken(
            configuration["Jwt:Issuer"] ?? "KeepSake.Api",
            configuration["Jwt:Audience"] ?? "KeepSake.Client",
            claims,
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return Ok(new AuthResponse(new JwtSecurityTokenHandler().WriteToken(token), expires, user.Id, user.Email ?? "", roles.ToArray()));
    }
}
