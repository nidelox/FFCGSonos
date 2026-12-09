namespace OfficeSonos.Api.Authorization;

public static class AuthorizationPolicies
{
    public const string Controller = "SonosController";
    public const string Administrator = "SonosAdministrator";
    public const string ControllerOrAdministrator = "SonosControllerOrAdministrator";
    public const string ControllerRole = "Sonos.Controller";
    public const string AdministratorRole = "Sonos.Administrator";
}
