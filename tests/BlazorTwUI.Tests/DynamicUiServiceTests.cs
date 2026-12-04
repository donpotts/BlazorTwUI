using BlazorTwUI.Models;
using BlazorTwUI.Services;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class DynamicUiServiceTests : TestContext
{
    private sealed class FakeStore : IAppearanceStore
    {
        public AppearanceState State { get; set; } = new();
        public AppearanceSaveResult SaveResult { get; set; } = new() { Saved = true };
        public int Saves;
        public Task<AppearanceState> LoadAsync() => Task.FromResult(State);
        public Task<AppearanceSaveResult> SaveAsync(AppearanceChoice c) { Saves++; return Task.FromResult(SaveResult); }
        public Task<AppearanceSaveResult> ResetAsync() => Task.FromResult(new AppearanceSaveResult { Saved = true });
    }

    private (DynamicUiService svc, FakeStore store) Make(FakeStore store)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var theme = new ThemeService(JSInterop.JSRuntime);
        return (new DynamicUiService(JSInterop.JSRuntime, theme, store), store);
    }

    [Fact]
    public async Task A_forbidden_choice_is_refused_before_the_store_is_asked()
    {
        var store = new FakeStore { State = new AppearanceState { MyRules = [new AppearanceRule { Role = "Viewer", Locks = { [AppearanceFacet.Look] = "fluent" } }] } };
        var (svc, _) = Make(store);
        await svc.InitializeAsync();
        Assert.Equal("fluent", svc.Choice.Look);   // locked value shown even though nothing was saved

        var ok = await svc.SaveAsync(new AppearanceChoice { Look = "glass" });
        Assert.False(ok);
        Assert.Equal(0, store.Saves);
        Assert.Contains("Viewer role", Assert.Single(svc.LastProblems).Message);
        Assert.Equal("fluent", svc.Choice.Look);
    }

    [Fact]
    public async Task A_save_the_server_refuses_keeps_the_last_good_choice_and_says_why()
    {
        var store = new FakeStore { SaveResult = new AppearanceSaveResult { Saved = false, Problems = [new(AppearanceFacet.Look, "glass", "Frosted glass is not allowed for design style in your role.")] } };
        var (svc, _) = Make(store);
        await svc.InitializeAsync();
        var ok = await svc.SaveAsync(new AppearanceChoice { Look = "glass" });
        Assert.False(ok);
        Assert.Equal("twui", svc.Choice.Look);
        Assert.Single(svc.LastProblems);
    }

    [Fact]
    public async Task A_save_that_throws_is_reported_not_swallowed()
    {
        var store = new ThrowingStore();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var svc = new DynamicUiService(JSInterop.JSRuntime, new ThemeService(JSInterop.JSRuntime), store);
        await svc.InitializeAsync();
        var ok = await svc.SaveAsync(new AppearanceChoice { Density = "compact" });
        Assert.False(ok);
        Assert.Contains("could not be saved", svc.LastError);
        Assert.Equal("comfortable", svc.Choice.Density);
    }

    private sealed class ThrowingStore : IAppearanceStore
    {
        public Task<AppearanceState> LoadAsync() => Task.FromResult(new AppearanceState());
        public Task<AppearanceSaveResult> SaveAsync(AppearanceChoice c) => throw new HttpRequestException("offline");
        public Task<AppearanceSaveResult> ResetAsync() => Task.FromResult(new AppearanceSaveResult { Saved = true });
    }

    [Fact]
    public async Task A_saved_choice_is_applied_and_remembered()
    {
        var (svc, store) = Make(new FakeStore());
        await svc.InitializeAsync();
        Assert.True(await svc.SaveAsync(new AppearanceChoice { Look = "material", Density = "compact", TextScale = "1.2" }));
        Assert.Equal(1, store.Saves);
        Assert.Equal("material", svc.Choice.Look);
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "btuiDynamic.apply");
    }

    [Fact]
    public async Task A_load_failure_shows_the_standard_look_and_an_honest_message()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var svc = new DynamicUiService(JSInterop.JSRuntime, new ThemeService(JSInterop.JSRuntime), new BrokenLoad());
        await svc.InitializeAsync();
        Assert.Contains("could not be loaded", svc.LastError);
        Assert.Equal("twui", svc.Choice.Look);
    }

    private sealed class BrokenLoad : IAppearanceStore
    {
        public Task<AppearanceState> LoadAsync() => throw new HttpRequestException("no route");
        public Task<AppearanceSaveResult> SaveAsync(AppearanceChoice c) => Task.FromResult(new AppearanceSaveResult { Saved = true });
        public Task<AppearanceSaveResult> ResetAsync() => Task.FromResult(new AppearanceSaveResult { Saved = true });
    }
}
