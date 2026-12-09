using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSonos.Api.Authorization;

namespace OfficeSonos.Api.Controllers;

[ApiController]
[Route("api/access")]
public sealed class AccessController : ControllerBase
{
    [HttpGet("controller")]
    [Authorize(Policy = AuthorizationPolicies.Controller)]
    public IActionResult GetControllerAccess() => Ok(new { allowed = true });

    [HttpGet("administrator")]
    [Authorize(Policy = AuthorizationPolicies.Administrator)]
    public IActionResult GetAdministratorAccess() => Ok(new { allowed = true });
}
