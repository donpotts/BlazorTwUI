using BlazorTwUI.Models;
using Microsoft.JSInterop;

namespace BlazorTwUI.Services;

/// <summary>Where a person's appearance lives. An app supplies its own (the generated apps read and write the account over their API).</summary>
public interface IAppearanceStore
{
    Task<AppearanceState> LoadAsync();
    Task<AppearanceSaveResult> SaveAsync(AppearanceChoice choice);
    Task<AppearanceSaveResult> ResetAsync();
}

/// <summary>The default store: the browser only, no rules. Used by the kit's own demo and before an app wires an account store.</summary>
public sealed class BrowserAppearanceStore(IJSRuntime js) : IAppearanceStore
{
    public async Task<AppearanceState> LoadAsync()
    {
        var cached = await js.InvokeAsync<AppearanceChoice?>("btuiDynamic.readCache");
        return new AppearanceState { Saved = cached };
    }

    public async Task<AppearanceSaveResult> SaveAsync(AppearanceChoice choice)
    {
        await js.InvokeVoidAsync("btuiDynamic.cache", choice);
        return new AppearanceSaveResult { Saved = true };
    }

    public async Task<AppearanceSaveResult> ResetAsync()
    {
        await js.InvokeVoidAsync("btuiDynamic.cache", new AppearanceChoice());
        return new AppearanceSaveResult { Saved = true };
    }
}

/// <summary>
/// The Dynamic UI for one person. Loads their state, applies it, and saves a change through the store. A refused save
/// (the server said no) leaves the page on the last good choice and reports the plain-words reasons; it never pretends.
/// </summary>
public sealed class DynamicUiService(IJSRuntime js, ThemeService theme, IAppearanceStore store)
{
    public AppearanceChoice Choice { get; private set; } = new();
    public AppearanceChoice WorkspaceDefault { get; private set; } = new();
    public EffectiveAppearance Effective { get; private set; } = new();
    public bool Loaded { get; private set; }
    public string? LastError { get; private set; }
    public List<AppearanceViolation> LastProblems { get; private set; } = [];

    public event Action? OnChange;

    /// <summary>Load again, for example after someone signs in or out and the account behind the store has changed.</summary>
    public Task ReloadAsync()
    {
        Loaded = false;
        return InitializeAsync();
    }

    public async Task InitializeAsync()
    {
        if (Loaded) return;
        try
        {
            var state = await store.LoadAsync();
            WorkspaceDefault = state.WorkspaceDefault;
            Effective = AppearancePolicy.Resolve(state.MyRules);
            Choice = AppearancePolicy.Apply(state.Saved, Effective, WorkspaceDefault);
            await ApplyAsync(Choice);
            LastError = null;
        }
        catch (Exception ex)
        {
            // Show it. A silent failure here looked like a saved choice in the first version of this feature.
            LastError = "Your appearance settings could not be loaded. The standard look is shown. " + ex.Message;
        }
        Loaded = true;
        OnChange?.Invoke();
    }

    public async Task<bool> SaveAsync(AppearanceChoice proposed)
    {
        LastProblems = AppearancePolicy.Validate(proposed, Effective);
        LastError = null;
        if (LastProblems.Count > 0) { OnChange?.Invoke(); return false; }   // refused here too, before asking the server

        AppearanceSaveResult result;
        try { result = await store.SaveAsync(proposed); }
        catch (Exception ex) { LastError = "Your choice could not be saved. " + ex.Message; OnChange?.Invoke(); return false; }

        if (!result.Saved)
        {
            LastProblems = result.Problems;
            LastError = result.Error ?? (result.Problems.Count == 0 ? "Your choice could not be saved." : null);
            OnChange?.Invoke();
            return false;
        }
        Choice = proposed.Clone();
        await ApplyAsync(Choice);
        await js.InvokeVoidAsync("btuiDynamic.cache", Choice);
        LastProblems = [];
        OnChange?.Invoke();
        return true;
    }

    public async Task<bool> ResetAsync()
    {
        var result = await store.ResetAsync();
        if (!result.Saved) { LastError = result.Error ?? "Your choice could not be reset."; OnChange?.Invoke(); return false; }
        Choice = AppearancePolicy.Apply(null, Effective, WorkspaceDefault);
        await ApplyAsync(Choice);
        await js.InvokeVoidAsync("btuiDynamic.cache", Choice);
        LastProblems = []; LastError = null;
        OnChange?.Invoke();
        return true;
    }

    private async Task ApplyAsync(AppearanceChoice c)
    {
        await js.InvokeVoidAsync("btuiDynamic.apply", new
        {
            look = c.Look, density = c.Density, layout = c.Layout, motion = c.Motion,
            direction = c.Direction, textScale = c.TextScale
        });
        await theme.SetModeAsync(c.Mode switch { "light" => ThemeMode.Light, "dark" => ThemeMode.Dark, _ => ThemeMode.System });
        if (AppearanceCatalog.IsCustomAccent(c.Accent)) await theme.SetCustomAccentAsync(c.Accent);
        else if (Enum.TryParse<AccentTheme>(c.Accent, true, out var accent)) await theme.SetAccentAsync(accent);
        await theme.SetContrastAsync(c.Contrast switch { "high" => ContrastMode.High, "standard" => ContrastMode.Standard, _ => ContrastMode.System });
    }
}
