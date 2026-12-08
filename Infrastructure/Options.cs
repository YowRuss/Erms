namespace Erms.Infrastructure;

public sealed class AppOptions
{
    public const string SectionName = "App";

    public string Name { get; set; } = "ERMS";
    public string OrganizationName { get; set; } = "Schools Division Office";

    /// <summary>IANA zone for business dates. Works on Windows (.NET ICU) and Linux.</summary>
    public string TimeZone { get; set; } = "Asia/Manila";

    /// <summary>
    /// Origin used in emailed links, without any virtual-directory path (e.g. https://erms.example.gov.ph).
    /// Set it in production so reset links cannot be poisoned through the Host header.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    public int SessionIdleTimeoutMinutes { get; set; } = 30;
}

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    public LoginThrottleOptions LoginThrottle { get; set; } = new();
    public int PasswordResetTokenMinutes { get; set; } = 60;
    public int PendingPasswordChangeMinutes { get; set; } = 15;
}

public sealed class LoginThrottleOptions
{
    /// <summary>Failures allowed inside the window. The next attempt (the 6th by default) gets HTTP 429.</summary>
    public int MaxFailedAttempts { get; set; } = 5;
    public int WindowSeconds { get; set; } = 60;
}

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    /// <summary>Leave empty in development: emails are written to the log instead of sent.</summary>
    public string? Host { get; set; }
    public int Port { get; set; } = 587;

    /// <summary>Auto, StartTls, SslOnConnect or None.</summary>
    public string Security { get; set; } = "StartTls";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@localhost";
    public string FromName { get; set; } = "ERMS";
}

public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public string AdminUsername { get; set; } = "admin";
    public string? AdminEmail { get; set; }

    /// <summary>If empty, a random password is generated and written once to the startup log.</summary>
    public string? AdminPassword { get; set; }
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Fixed so Add-Migration works without a live connection (no AutoDetect).</summary>
    public string ServerVersion { get; set; } = "8.0.36";

    /// <summary>Apply pending migrations at startup. Off by default; use Update-Database.</summary>
    public bool AutoMigrate { get; set; }
}
