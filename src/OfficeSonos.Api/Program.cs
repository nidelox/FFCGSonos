using Azure.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Web;
using OfficeSonos.Api.Authorization;
using OfficeSonos.Api.Hosting;
using OfficeSonos.Api.Sonos;

var builder = WebApplication.CreateBuilder(args);

var azureAd = builder.Configuration.GetSection("AzureAd");
builder.Services.AddControllers();
builder.Services.AddHealthChecks();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApi(azureAd);
builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters.RoleClaimType = "roles";
    options.TokenValidationParameters.NameClaimType = "name";
});
builder.Services.AddSingleton<IAuthorizationHandler, ApiScopeAuthorizationHandler>();
var azureCredential = AzureCredentialFactory.Create(builder.Environment);
builder.Services.AddSingleton<TokenCredential>(azureCredential);
builder.Services.AddSonosAuthorizationStateStore(
    builder.Configuration,
    builder.Environment,
    azureCredential);
builder.Services.AddOfficeSonosPersistence(
    builder.Configuration,
    builder.Environment,
    azureCredential);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient<ISonosAuthorizationClient, SonosAuthorizationClient>();
builder.Services.AddHttpClient<ISonosHouseholdClient, SonosHouseholdClient>();
builder.Services.AddHttpClient<ISonosPlaybackClient, SonosPlaybackClient>();
builder.Services.AddSingleton<IStagedSonosAuthorizationStore, InMemoryStagedSonosAuthorizationStore>();
builder.Services.AddSingleton<ISonosConnectionManager, SonosConnectionManager>();

var requiredScope = azureAd["ApiScope"] ?? "access_as_user";
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireRole(AuthorizationPolicies.ControllerRole)
        .AddRequirements(new ApiScopeRequirement(requiredScope))
        .Build();
    options.AddPolicy(AuthorizationPolicies.Controller, policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole(AuthorizationPolicies.ControllerRole)
            .AddRequirements(new ApiScopeRequirement(requiredScope)));
    options.AddPolicy(AuthorizationPolicies.Administrator, policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole(AuthorizationPolicies.AdministratorRole)
            .AddRequirements(new ApiScopeRequirement(requiredScope)));
    options.AddPolicy(AuthorizationPolicies.ControllerOrAdministrator, policy =>
        policy.RequireAuthenticatedUser()
            .RequireRole(
                AuthorizationPolicies.ControllerRole,
                AuthorizationPolicies.AdministratorRole)
            .AddRequirements(new ApiScopeRequirement(requiredScope)));
});

var app = builder.Build();

app.UseHttpsRedirectionInDevelopment();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();

public partial class Program;
