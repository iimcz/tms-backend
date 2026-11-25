namespace tms_backend.Auth;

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

public static class AppPolicies
{
    public const string Administrator = "AdministratorOnly";
    public const string ChatUser = "ChatUser";
}
