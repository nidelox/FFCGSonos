using Microsoft.AspNetCore.Authorization;

namespace OfficeSonos.Api.Authorization;

public sealed record ApiScopeRequirement(string Scope) : IAuthorizationRequirement;
