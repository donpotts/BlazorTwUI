namespace BlazorTwUI.Models;

/// <summary>
/// What the account store hands the page: the person's saved choice (if any), the workspace default and the rules of
/// the roles THIS person holds. The page combines them with the same <see cref="AppearancePolicy"/> the server uses.
/// </summary>
public sealed class AppearanceState
{
    public AppearanceChoice? Saved { get; set; }
    public AppearanceChoice WorkspaceDefault { get; set; } = new();
    public List<AppearanceRule> MyRules { get; set; } = [];
}

public sealed class AppearanceSaveResult
{
    public bool Saved { get; set; }
    public List<AppearanceViolation> Problems { get; set; } = [];
    public string? Error { get; set; }
}
