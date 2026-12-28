using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace KeepSake.API.Services;

/// <summary>The key that signs logins. It is never stored in a committed settings file.</summary>
public sealed class JwtSigningKey(SymmetricSecurityKey key)
{
    public SymmetricSecurityKey Key { get; } = key;

    public static JwtSigningKey Load(IConfiguration configuration, IHostEnvironment environment)
    {
        var value = configuration["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(value))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Jwt:Key must be configured outside Development. Use an environment variable or secret store.");
            var path = Path.Combine(environment.ContentRootPath, "App_Data", "development-jwt.key");
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
            }
            value = File.ReadAllText(path).Trim();
        }
        if (Encoding.UTF8.GetByteCount(value) < 32) throw new InvalidOperationException("Jwt:Key must be at least 32 characters.");
        return new JwtSigningKey(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(value)));
    }
}
