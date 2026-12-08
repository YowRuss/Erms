namespace Erms.Models.Constants;

/// <summary>Why a step took effect. Stored, not displayed raw - see StepReasons.Label.</summary>
public static class StepReasons
{
    /// <summary>The starting point: the step and date the employee entered the present position.</summary>
    public const string Initial = "INITIAL";

    /// <summary>CSC-DBM JC No. 1 s. 2012, length of service.</summary>
    public const string LengthOfService = "LENGTH";

    /// <summary>CSC-DBM JC No. 1 s. 2012, meritorious performance. Granted by hand, never by the scan.</summary>
    public const string Meritorious = "MERIT";

    /// <summary>A new position: the step is set afresh and the service clock restarts.</summary>
    public const string Promotion = "PROMOTION";

    /// <summary>Fixing an entry that was wrong.</summary>
    public const string Correction = "CORRECTION";

    public static readonly string[] All = [Initial, LengthOfService, Meritorious, Promotion, Correction];

    public static string Label(string? reason) => reason switch
    {
        Initial => "Initial step",
        LengthOfService => "Length of service",
        Meritorious => "Meritorious performance",
        Promotion => "Promotion / new position",
        Correction => "Correction",
        _ => reason ?? "—",
    };
}