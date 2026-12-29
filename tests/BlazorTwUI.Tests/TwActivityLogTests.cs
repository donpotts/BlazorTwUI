using BlazorTwUI.Components.UI;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwActivityLogTests : TestContext
{
    private readonly BunitJSModuleInterop _module;

    public TwActivityLogTests()
    {
        _module = JSInterop.SetupModule("./js/tw-activity-log.mjs");
        _module.SetupVoid("followTail", _ => true).SetVoidResult();
    }

    [Theory]
    [InlineData("proposal.approved", "Proposal approved")]
    [InlineData("awaiting_approval", "Awaiting approval")]
    [InlineData("openURL", "Open URL")]
    [InlineData("APIRequest", "API request")]
    [InlineData("file-upload", "File upload")]
    [InlineData("click", "Click")]
    public void Badge_uses_readable_kind_and_preserves_original_id(string kind, string label)
    {
        var cut = RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, new[]
        {
            new TwActivityLog.ActivityEntry(DateTime.UtcNow, kind, "An event")
        }));
        var row = cut.Find("[data-testid=activity-entry]");
        var badge = row.QuerySelector("span")!;

        Assert.Equal(kind, row.GetAttribute("data-kind"));
        Assert.Equal(label, badge.TextContent);
        Assert.Contains("text-xs", badge.ClassList);
        Assert.DoesNotContain("uppercase", badge.ClassList);
        Assert.DoesNotContain("text-[10px]", badge.ClassList);
    }

    [Fact]
    public void Kind_formatting_does_not_change_log_content_or_kind_colors()
    {
        var cut = RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, new[]
        {
            new TwActivityLog.ActivityEntry(DateTime.UtcNow, "error", "<message>", "More detail")
        }));
        var row = cut.Find("[data-testid=activity-entry]");
        Assert.Contains("bg-red-100", row.QuerySelector("span")!.ClassList);
        Assert.Contains("<message>", row.TextContent);
        Assert.Contains("More detail", row.TextContent);
        Assert.Equal("1 event", cut.Find("[data-testid=activity-count]").TextContent);
    }

    [Fact]
    public void Follows_initial_and_changed_entries_but_not_unchanged_rerenders()
    {
        var entries = new List<TwActivityLog.ActivityEntry> { new(DateTime.UtcNow, "click", "First") };
        var cut = RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Single(_module.Invocations["followTail"]));

        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        Assert.Single(_module.Invocations["followTail"]);

        entries.Add(new(DateTime.UtcNow, "type", "Second"));
        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Equal(2, _module.Invocations["followTail"].Count));

        entries[0] = entries[0] with { Text = "Changed" };
        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Equal(3, _module.Invocations["followTail"].Count));
    }

    [Fact]
    public void Queues_changes_during_an_in_flight_follow()
    {
        using var context = new TestContext();
        var module = context.JSInterop.SetupModule("./js/tw-activity-log.mjs");
        var follow = module.SetupVoid("followTail", _ => true);
        var entries = new List<TwActivityLog.ActivityEntry> { new(DateTime.UtcNow, "click", "First") };
        var cut = context.RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Single(module.Invocations["followTail"]));

        entries.Add(new(DateTime.UtcNow, "type", "Second"));
        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        Assert.Single(module.Invocations["followTail"]);
        follow.SetVoidResult();
        cut.WaitForAssertion(() => Assert.Equal(2, module.Invocations["followTail"].Count));
    }

    [Fact]
    public async Task Disposal_during_an_in_flight_follow_does_not_run_queued_work()
    {
        using var context = new TestContext();
        var module = context.JSInterop.SetupModule("./js/tw-activity-log.mjs");
        var follow = module.SetupVoid("followTail", _ => true);
        var entries = new List<TwActivityLog.ActivityEntry> { new(DateTime.UtcNow, "click", "First") };
        var cut = context.RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Single(module.Invocations["followTail"]));

        entries.Add(new(DateTime.UtcNow, "type", "Second"));
        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        await cut.Instance.DisposeAsync();
        follow.SetVoidResult();
        await cut.InvokeAsync(() => Task.CompletedTask);
        Assert.Single(module.Invocations["followTail"]);
    }

    [Fact]
    public void Javascript_follow_failure_does_not_break_later_renders()
    {
        using var context = new TestContext();
        var module = context.JSInterop.SetupModule("./js/tw-activity-log.mjs");
        module.SetupVoid("followTail", _ => true).SetException(new JSException("follow failed"));
        var entries = new List<TwActivityLog.ActivityEntry> { new(DateTime.UtcNow, "click", "First") };
        var cut = context.RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Single(module.Invocations["followTail"]));

        entries.Add(new(DateTime.UtcNow, "type", "Second"));
        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        cut.WaitForAssertion(() => Assert.Equal("2 events", cut.Find("[data-testid=activity-count]").TextContent));
        Assert.Equal(2, module.Invocations["followTail"].Count);
    }

    [Fact]
    public void Javascript_import_failure_does_not_break_later_renders()
    {
        using var context = new TestContext();
        context.Services.AddSingleton<IJSRuntime>(new FailingImportRuntime());
        var entries = new List<TwActivityLog.ActivityEntry> { new(DateTime.UtcNow, "click", "First") };
        var cut = context.RenderComponent<TwActivityLog>(p => p.Add(c => c.Entries, entries));
        entries.Add(new(DateTime.UtcNow, "type", "Second"));
        cut.SetParametersAndRender(p => p.Add(c => c.Entries, entries));
        Assert.Equal("2 events", cut.Find("[data-testid=activity-count]").TextContent);
    }

    [Fact]
    public async Task Javascript_disposal_failure_is_handled()
    {
        using var context = new TestContext();
        context.Services.AddSingleton<IJSRuntime>(new FailingDisposalRuntime());
        var cut = context.RenderComponent<TwActivityLog>();
        await cut.Instance.DisposeAsync();
    }

    private sealed class FailingImportRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            ValueTask.FromException<T>(new JSException("import failed"));

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<T>(identifier, args);
    }

    private sealed class FailingDisposalRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            ValueTask.FromResult((T)(object)new FailingDisposalModule());

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<T>(identifier, args);
    }

    private sealed class FailingDisposalModule : IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<T>(identifier, args);
        public ValueTask DisposeAsync() => ValueTask.FromException(new JSException("dispose failed"));
    }
}
