using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Firmeza.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Firmeza.Infrastructure.Services;

/// <summary>
/// Implementación de la generación de tokens JWT para la autenticación de usuarios.
/// Lee los parámetros desde variables de entorno o configuración y firma digitalmente el token con HMAC-SHA256.
/// </summary>
public class JwtTokenGenerator(IConfiguration configuration) : IJwtTokenGenerator
{
    public const string DevelopmentFallbackKey = "FirmezaDevOnlyJwtKey_ChangeInProduction_2026!#Minimum32Chars";

    public static string ResolveSecretKey(IConfiguration configuration, bool isDevelopment = false)
    {
        var candidates = new[]
        {
            configuration["JwtSettings:SecretKey"],
            configuration["Jwt:SecretKey"],
            configuration["JWT_SECRET_KEY"],
            Environment.GetEnvironmentVariable("JwtSettings__SecretKey"),
            Environment.GetEnvironmentVariable("Jwt__SecretKey"),
            Environment.GetEnvironmentVariable("JWT_SECRET_KEY")
        };

        var resolved = candidates.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        if (!string.IsNullOrWhiteSpace(resolved))
        {
            return resolved.Trim();
        }

        var envName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
        if (isDevelopment || envName.Equals("Development", StringComparison.OrdinalIgnoreCase))
        {
            return DevelopmentFallbackKey;
        }

        throw new InvalidOperationException(
            "La clave secreta JWT no está configurada. Defina la variable de entorno 'JwtSettings__SecretKey' (o 'JWT_SECRET_KEY') con al menos 32 caracteres.");
    }

    public static string ResolveIssuer(IConfiguration configuration) =>
        FirstNonEmpty(
            configuration["JwtSettings:Issuer"],
            configuration["Jwt:Issuer"],
            Environment.GetEnvironmentVariable("JwtSettings__Issuer"),
            Environment.GetEnvironmentVariable("JWT_ISSUER")) ?? "FirmezaAPI";

    public static string ResolveAudience(IConfiguration configuration) =>
        FirstNonEmpty(
            configuration["JwtSettings:Audience"],
            configuration["Jwt:Audience"],
            Environment.GetEnvironmentVariable("JwtSettings__Audience"),
            Environment.GetEnvironmentVariable("JWT_AUDIENCE")) ?? "FirmezaApp";

    public string GenerateToken(string userId, string email, string role)
    {
        var secretKey = ResolveSecretKey(configuration);
        var issuer = ResolveIssuer(configuration);
        var audience = ResolveAudience(configuration);

        var expirationHoursRaw = configuration["Jwt:ExpirationHours"];
        var expirationHours = int.TryParse(expirationHoursRaw, out var hours) ? hours : 8;

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));
        var signingCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId),
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(JwtRegisteredClaimNames.Email, email),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Role, role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(expirationHours),
            Issuer = issuer,
            Audience = audience,
            SigningCredentials = signingCredentials
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);

        return tokenHandler.WriteToken(token);
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
