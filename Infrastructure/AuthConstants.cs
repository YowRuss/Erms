namespace Erms.Infrastructure;

public static class AuthSchemes
{
    /// <summary>Main session cookie.</summary>
    public const string Main = "Erms.Auth";

    /// <summary>Short-lived cookie holding only the UserId while a forced password change is pending.</summary>
    public const string PendingPasswordChange = "Erms.PwdChange";

    public const string MainCookieName = "Erms.Auth";
    public const string PendingCookieName = "Erms.PwdChange";
}

public static class ErmsClaims
{
    public const string FullName = "erms:full_name";
    public const string EmployeeType = "erms:employee_type";
    public const string RoleLabel = "erms:role_label";
    public const string RoleId = "erms:role_id";
    public const string SecurityStamp = "erms:stamp";
}

public static class Policies
{
    public const string HrOrAdmin = "HrOrAdmin";
    public const string AdminOnly = "AdminOnly";
    public const string Employee = "Employee";

    /// <summary>EMP-T only (seminar claims).</summary>
    public const string TeachingEmployee = "TeachingEmployee";
}

public static class CacheKeys
{
    public static string UserSession(int userId) => $"user-session:{userId}";
}
