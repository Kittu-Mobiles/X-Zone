using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using XZone.Api.Models;

namespace XZone.Api.Services;

public class TokenService
{
    private readonly IConfiguration _config;
    private readonly JwtSigningKey _key;

    public TokenService(IConfiguration config, JwtSigningKey key)
    {
        _config = config;
        _key = key;
    }

    public string CreateToken(User user)
    {
        var claims = new List<Claim>
        {
            new("uid", user.Id.ToString()),
            new("name", user.FullName),
            new("email", user.Email),
            new("role", user.Role.ToString()),
            // checked on every request: a password change, reset or block makes older tokens invalid
            new("tv", user.TokenVersion.ToString()),
        };

        var creds = new SigningCredentials(new SymmetricSecurityKey(_key.Bytes), SecurityAlgorithms.HmacSha256);
        var hours = int.TryParse(_config["Jwt:ExpiryHours"], out var h) ? h : 24;

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddHours(hours),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
