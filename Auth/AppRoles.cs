namespace tms_backend.Auth;

/// <summary>Well-known role names. The TMS UI is used by Administrators and Researchers (including chat); Guest exists for external systems ingesting the same JWT.</summary>
public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Researcher = "Researcher";
    public const string Guest = "Guest";

    /// <summary>
    /// All well-known roles. Seeded at startup and the minimum-coverage set enforced on user
    /// create/role updates - every user must hold at least one of them.
    /// </summary>
    public static readonly string[] All = [Administrator, Researcher, Guest];
}

/// <summary>Authorization policy names registered in <c>AddIdentityAndAuthentication</c>.</summary>
public static class AppPolicies
{
    /// <summary>Requires the Administrator role; applied to all management endpoints.</summary>
    public const string Administrator = "AdministratorOnly";

    /// <summary>Requires an authenticated Administrator or Researcher (JWT or MCP token); used by chat and MCP token endpoints.</summary>
    public const string ChatUser = "ChatUser";
}
