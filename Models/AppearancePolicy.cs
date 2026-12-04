namespace BlazorTwUI.Models;

/// <summary>
/// The Dynamic UI rules, kept as plain code with no browser or server dependency so the SAME checks run in the
/// browser (to show only what a person may do) and on the server (to refuse anything else). A control that is
/// hidden is never the protection: the server calls <see cref="AppearancePolicy.Validate"/> on every save.
/// </summary>
public enum AppearanceFacet
{
    Look,
    Mode,
    Accent,
    Contrast,
    TextScale,
    Density,
    Direction,
    Motion,
    Layout
}

/// <summary>What a person's appearance choice is made of. Every value is a short key; words on screen come from <see cref="AppearanceWords"/>.</summary>
public sealed class AppearanceChoice
{
    public string Look { get; set; } = "twui";
    public string Mode { get; set; } = "system";
    public string Accent { get; set; } = "indigo";
    public string Contrast { get; set; } = "system";
    public string TextScale { get; set; } = "1";
    public string Density { get; set; } = "comfortable";
    public string Direction { get; set; } = "ltr";
    public string Motion { get; set; } = "system";
    public string Layout { get; set; } = "sidebar";

    public string Get(AppearanceFacet facet) => facet switch
    {
        AppearanceFacet.Look => Look,
        AppearanceFacet.Mode => Mode,
        AppearanceFacet.Accent => Accent,
        AppearanceFacet.Contrast => Contrast,
        AppearanceFacet.TextScale => TextScale,
        AppearanceFacet.Density => Density,
        AppearanceFacet.Direction => Direction,
        AppearanceFacet.Motion => Motion,
        _ => Layout
    };

    public void Set(AppearanceFacet facet, string value)
    {
        switch (facet)
        {
            case AppearanceFacet.Look: Look = value; break;
            case AppearanceFacet.Mode: Mode = value; break;
            case AppearanceFacet.Accent: Accent = value; break;
            case AppearanceFacet.Contrast: Contrast = value; break;
            case AppearanceFacet.TextScale: TextScale = value; break;
            case AppearanceFacet.Density: Density = value; break;
            case AppearanceFacet.Direction: Direction = value; break;
            case AppearanceFacet.Motion: Motion = value; break;
            default: Layout = value; break;
        }
    }

    public AppearanceChoice Clone()
    {
        var copy = new AppearanceChoice();
        foreach (var f in AppearanceCatalog.Facets) copy.Set(f, Get(f));
        return copy;
    }
}

/// <summary>
/// One role's rules, stored as data by an administrator. <see cref="Locks"/> fixes a facet to one value;
/// <see cref="Allowed"/> limits a facet to the listed values. A facet with neither is free.
/// </summary>
public sealed class AppearanceRule
{
    public string Role { get; set; } = "";
    public Dictionary<AppearanceFacet, string> Locks { get; set; } = [];
    public Dictionary<AppearanceFacet, List<string>> Allowed { get; set; } = [];
}

/// <summary>What one person may do after all their roles are combined.</summary>
public sealed class EffectiveAppearance
{
    /// <summary>Facet -> the value it is fixed to, and the role that fixed it (so the screen can say "Locked by the Viewer role").</summary>
    public Dictionary<AppearanceFacet, (string Value, string Role)> Locks { get; } = [];

    /// <summary>Facet -> the values the person may pick. A facet that is missing here is free (any valid value).</summary>
    public Dictionary<AppearanceFacet, List<string>> Allowed { get; } = [];

    public bool IsLocked(AppearanceFacet facet) => Locks.ContainsKey(facet);

    public bool Permits(AppearanceFacet facet, string value) =>
        Locks.TryGetValue(facet, out var l)
            ? string.Equals(l.Value, value, StringComparison.OrdinalIgnoreCase)
            : !Allowed.TryGetValue(facet, out var list) || list.Contains(value, StringComparer.OrdinalIgnoreCase);

    /// <summary>The values to offer on screen for a facet: locked -> just that one; limited -> the list; free -> every valid value.</summary>
    public IReadOnlyList<string> Offer(AppearanceFacet facet)
    {
        if (Locks.TryGetValue(facet, out var l)) return [l.Value];
        var valid = AppearanceCatalog.ValidValues(facet);
        if (!Allowed.TryGetValue(facet, out var list)) return valid;
        return valid.Where(v => list.Contains(v, StringComparer.OrdinalIgnoreCase)).ToList();
    }
}

public sealed record AppearanceViolation(AppearanceFacet Facet, string Value, string Message);

public static class AppearanceCatalog
{
    public static readonly AppearanceFacet[] Facets = Enum.GetValues<AppearanceFacet>();

    public static readonly string[] Looks = ["twui", "fluent", "material", "glass"];
    public static readonly string[] Modes = ["light", "dark", "system"];
    public static readonly string[] Accents = ["indigo", "emerald", "rose", "amber", "violet", "sky", "cyan", "teal", "fuchsia", "pink", "orange", "slate"];
    /// <summary>Swatch colour shown in the picker for each accent (the accent itself is applied by the theme layer).</summary>
    public static readonly Dictionary<string, string> AccentSwatches = new()
    {
        ["indigo"] = "#4f46e5", ["emerald"] = "#10b981", ["rose"] = "#f43f5e", ["amber"] = "#f59e0b", ["violet"] = "#8b5cf6", ["sky"] = "#0ea5e9",
        ["cyan"] = "#06b6d4", ["teal"] = "#14b8a6", ["fuchsia"] = "#d946ef", ["pink"] = "#ec4899", ["orange"] = "#f97316", ["slate"] = "#64748b"
    };

    public static readonly string[] Contrasts = ["system", "standard", "high"];
    public static readonly string[] Densities = ["compact", "comfortable", "spacious"];
    public static readonly string[] Directions = ["ltr", "rtl"];
    public static readonly string[] Motions = ["system", "reduced", "full"];
    public static readonly string[] Layouts = ["sidebar", "top", "dock"];

    /// <summary>Text size steps (a free number would let a script send 0.0001).</summary>
    public static readonly string[] TextScales = ["0.85", "0.9", "1", "1.1", "1.2", "1.35"];

    public static IReadOnlyList<string> ValidValues(AppearanceFacet facet) => facet switch
    {
        AppearanceFacet.Look => Looks,
        AppearanceFacet.Mode => Modes,
        AppearanceFacet.Accent => Accents,
        AppearanceFacet.Contrast => Contrasts,
        AppearanceFacet.TextScale => TextScales,
        AppearanceFacet.Density => Densities,
        AppearanceFacet.Direction => Directions,
        AppearanceFacet.Motion => Motions,
        _ => Layouts
    };

    public static bool IsValid(AppearanceFacet facet, string? value) =>
        value is not null && ValidValues(facet).Contains(value, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A custom accent colour is the one open value, so it has its own check: a six-digit hex only.
    /// It is written into a stylesheet, so nothing else may pass.
    /// </summary>
    public static bool IsCustomAccent(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}

/// <summary>Plain-language names for facets and values. The only place these words live, so a screen never prints a code name.</summary>
public static class AppearanceWords
{
    public static string Facet(AppearanceFacet facet) => facet switch
    {
        AppearanceFacet.Look => "Design style",
        AppearanceFacet.Mode => "Light or dark",
        AppearanceFacet.Accent => "Accent colour",
        AppearanceFacet.Contrast => "Contrast",
        AppearanceFacet.TextScale => "Text size",
        AppearanceFacet.Density => "Spacing",
        AppearanceFacet.Direction => "Reading direction",
        AppearanceFacet.Motion => "Motion",
        _ => "Layout"
    };

    public static string Value(AppearanceFacet facet, string value) => (facet, value.ToLowerInvariant()) switch
    {
        (AppearanceFacet.Look, "twui") => "Clean and crisp",
        (AppearanceFacet.Look, "fluent") => "Soft and layered",
        (AppearanceFacet.Look, "material") => "Rounded and tonal",
        (AppearanceFacet.Look, "glass") => "Frosted glass",
        (AppearanceFacet.Mode, "light") => "Light",
        (AppearanceFacet.Mode, "dark") => "Dark",
        (AppearanceFacet.Mode, "system") => "Follow my device",
        (AppearanceFacet.Contrast, "system") => "Follow my device",
        (AppearanceFacet.Contrast, "standard") => "Standard",
        (AppearanceFacet.Contrast, "high") => "High",
        (AppearanceFacet.Density, "compact") => "Compact",
        (AppearanceFacet.Density, "comfortable") => "Comfortable",
        (AppearanceFacet.Density, "spacious") => "Spacious",
        (AppearanceFacet.Direction, "ltr") => "Left to right",
        (AppearanceFacet.Direction, "rtl") => "Right to left",
        (AppearanceFacet.Motion, "system") => "Follow my device",
        (AppearanceFacet.Motion, "reduced") => "Reduced",
        (AppearanceFacet.Motion, "full") => "Full",
        (AppearanceFacet.Layout, "sidebar") => "Side menu",
        (AppearanceFacet.Layout, "top") => "Top menu",
        (AppearanceFacet.Layout, "dock") => "Bottom bar",
        (AppearanceFacet.TextScale, var t) => t == "1" ? "Standard" : $"{(int)Math.Round(double.Parse(t, System.Globalization.CultureInfo.InvariantCulture) * 100)}%",
        (AppearanceFacet.Accent, var a) when a.StartsWith('#') => "Custom colour",
        (_, var other) => char.ToUpperInvariant(other[0]) + other[1..]
    };
}

public static class AppearancePolicy
{
    /// <summary>
    /// Combines a person's roles. A lock in ANY role wins (the first role in the list that locks a facet names itself);
    /// an allowed list is the UNION across roles, and a role that limits nothing for a facet leaves it free.
    /// </summary>
    public static EffectiveAppearance Resolve(IEnumerable<AppearanceRule> rulesForMyRoles)
    {
        var rules = rulesForMyRoles.ToList();
        var result = new EffectiveAppearance();
        foreach (var facet in AppearanceCatalog.Facets)
        {
            var locking = rules.FirstOrDefault(r => r.Locks.ContainsKey(facet));
            if (locking is not null)
            {
                result.Locks[facet] = (locking.Locks[facet], locking.Role);
                continue;
            }
            if (rules.Count == 0 || rules.Any(r => !r.Allowed.ContainsKey(facet))) continue;   // some role leaves it free
            var union = rules.SelectMany(r => r.Allowed[facet]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            result.Allowed[facet] = union;
        }
        return result;
    }

    /// <summary>Every reason a choice must be refused. Empty means it may be saved. The server calls this on every save.</summary>
    public static List<AppearanceViolation> Validate(AppearanceChoice choice, EffectiveAppearance effective)
    {
        var problems = new List<AppearanceViolation>();
        foreach (var facet in AppearanceCatalog.Facets)
        {
            var value = choice.Get(facet);
            var known = AppearanceCatalog.IsValid(facet, value) || (facet == AppearanceFacet.Accent && AppearanceCatalog.IsCustomAccent(value));
            if (!known)
            {
                problems.Add(new(facet, value, $"{AppearanceWords.Facet(facet)} is not one of the available choices."));
                continue;
            }
            if (effective.Locks.TryGetValue(facet, out var lk))
            {
                if (!string.Equals(lk.Value, value, StringComparison.OrdinalIgnoreCase))
                    problems.Add(new(facet, value, $"{AppearanceWords.Facet(facet)} is set by the {lk.Role} role and cannot be changed."));
                continue;
            }
            if (facet == AppearanceFacet.Accent && AppearanceCatalog.IsCustomAccent(value))
            {
                if (effective.Allowed.ContainsKey(AppearanceFacet.Accent))
                    problems.Add(new(facet, value, "A custom colour is not allowed for your role."));
                continue;
            }
            if (!effective.Permits(facet, value))
                problems.Add(new(facet, value, $"{AppearanceWords.Value(facet, value)} is not allowed for {AppearanceWords.Facet(facet).ToLowerInvariant()} in your role."));
        }
        return problems;
    }

    /// <summary>
    /// What a person actually sees: locked facets are forced to the locked value, and a saved value that is no longer
    /// permitted (a rule changed after they chose) falls back to the workspace default. Never throws, so a changed
    /// rule cannot lock someone out of the page.
    /// </summary>
    public static AppearanceChoice Apply(AppearanceChoice? saved, EffectiveAppearance effective, AppearanceChoice workspaceDefault)
    {
        var result = (saved ?? workspaceDefault).Clone();
        foreach (var facet in AppearanceCatalog.Facets)
        {
            if (effective.Locks.TryGetValue(facet, out var lk)) { result.Set(facet, lk.Value); continue; }
            var value = result.Get(facet);
            var ok = (AppearanceCatalog.IsValid(facet, value) || (facet == AppearanceFacet.Accent && AppearanceCatalog.IsCustomAccent(value)))
                     && (effective.Permits(facet, value) || (facet == AppearanceFacet.Accent && AppearanceCatalog.IsCustomAccent(value) && !effective.Allowed.ContainsKey(facet)));
            if (!ok) result.Set(facet, workspaceDefault.Get(facet));
        }
        return result;
    }
}
