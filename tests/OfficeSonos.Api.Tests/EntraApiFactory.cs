using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace OfficeSonos.Api.Tests;

public sealed class EntraApiFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "https://issuer.test/";
    public const string Audience = "api://office-sonos-test";
    public const string Scope = "access_as_user";

    private static readonly SymmetricSecurityKey SigningKey = new(
        Encoding.UTF8.GetBytes("test-signing-key-that-is-at-least-32-bytes"));
    public Action<IServiceCollection>? ConfigureTestServices { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
                ["AzureAd:TenantId"] = "00000000-0000-0000-0000-000000000001",
                ["AzureAd:ClientId"] = "00000000-0000-0000-0000-000000000002",
                ["AzureAd:Audience"] = Audience,
                ["AzureAd:ApiScope"] = Scope,
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null!;
                options.MetadataAddress = null!;
                options.ConfigurationManager = null!;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = Issuer,
                    ValidateAudience = true,
                    ValidAudience = Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = SigningKey,
                    ValidateLifetime = true,
                    RoleClaimType = "roles",
                    NameClaimType = "name",
                    ClockSkew = TimeSpan.Zero,
                };
            });
            ConfigureTestServices?.Invoke(services);
        });
    }

    public static string CreateToken(
        string audience = Audience,
        string? role = null,
        string? scope = Scope)
    {
        var claims = new List<System.Security.Claims.Claim>
        {
            new("sub", "employee-1"),
            new("name", "Test Employee"),
        };

        if (role is not null)
        {
            claims.Add(new System.Security.Claims.Claim("roles", role));
        }

        if (scope is not null)
        {
            claims.Add(new System.Security.Claims.Claim("scp", scope));
        }

        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer: Issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));

        return new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token);
    }
}
