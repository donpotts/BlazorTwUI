using BlazorTwUI.Components.UI;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwDateRangePickerTests : TestContext
{
    [Fact]
    public void Preset_updates_both_bindings_and_emits_the_complete_inclusive_range()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        (DateTime Start, DateTime End)? emitted = null;
        var starts = new List<DateTime>();
        var ends = new List<DateTime>();
        var today = DateTime.Today;
        var cut = RenderComponent<TwDateRangePicker>(p => p
            .Add(c => c.StartDate, today.AddDays(-14))
            .Add(c => c.EndDate, today)
            .Add(c => c.StartDateChanged, value => starts.Add(value))
            .Add(c => c.EndDateChanged, value => ends.Add(value))
            .Add(c => c.OnRangeSelected, value => emitted = value));

        cut.Find("button[aria-haspopup=dialog]").Click();
        Assert.Equal("true", cut.Find("button[aria-haspopup=dialog]").GetAttribute("aria-expanded"));
        Assert.Equal("dialog", cut.Find("[role=dialog]").GetAttribute("role"));

        cut.FindAll("button").Single(button => button.TextContent.Contains("Last 7 Days")).Click();

        Assert.Equal(today.AddDays(-6), starts.Single());
        Assert.Equal(today, ends.Single());
        Assert.Equal((today.AddDays(-6), today), emitted);
        Assert.Contains("7 days", cut.Find("button[aria-haspopup=dialog]").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(cut.FindAll("[role=dialog]"));
    }

    [Fact]
    public void Calendar_bounds_disable_out_of_range_dates_and_external_parameters_refresh_the_value()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var start = new DateTime(2024, 2, 10);
        var cut = RenderComponent<TwDateRangePicker>(p => p
            .Add(c => c.StartDate, start)
            .Add(c => c.EndDate, start.AddDays(2))
            .Add(c => c.MinDate, start)
            .Add(c => c.MaxDate, start.AddDays(2)));

        cut.Find("button[aria-haspopup=dialog]").Click();
        Assert.True(cut.Find($"button[aria-label='{start.AddDays(-1):dddd, MMMM d, yyyy}']").HasAttribute("disabled"));
        Assert.True(cut.Find($"button[aria-label='{start.AddDays(3):dddd, MMMM d, yyyy}']").HasAttribute("disabled"));

        cut.SetParametersAndRender(p => p.Add(c => c.StartDate, start.AddDays(1)).Add(c => c.EndDate, start.AddDays(2)));
        Assert.Contains(start.AddDays(1).ToString("MMM dd, yyyy"), cut.Find("button[aria-haspopup=dialog]").TextContent);
    }

    [Fact]
    public void Disabled_trigger_cannot_open_the_calendar()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TwDateRangePicker>(p => p.Add(c => c.Disabled, true));

        Assert.True(cut.Find("button[aria-haspopup=dialog]").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[role=dialog]"));
    }

    [Fact]
    public void Preset_survives_parent_rerender_with_unchanged_parameters()
    {
        var start = new DateTime(2024, 2, 1);
        var cut = RenderComponent<TwDateRangePicker>(p => p
            .Add(c => c.StartDate, start).Add(c => c.EndDate, start.AddDays(1)));
        cut.Find("button[aria-haspopup=dialog]").Click();
        cut.FindAll("button").Single(button => button.TextContent.Contains("Last 7 Days")).Click();
        cut.SetParametersAndRender(p => p.Add(c => c.StartDate, start).Add(c => c.EndDate, start.AddDays(1)));
        Assert.Contains("7 days", cut.Find("button[aria-haspopup=dialog]").TextContent);
    }

    [Fact]
    public void Disabling_an_open_picker_closes_it_and_prevents_writes()
    {
        var events = 0;
        var cut = RenderComponent<TwDateRangePicker>(p => p
            .Add(c => c.OnRangeSelected, _ => events++));
        cut.Find("button[aria-haspopup=dialog]").Click();
        cut.SetParametersAndRender(p => p.Add(c => c.Disabled, true));
        Assert.Empty(cut.FindAll("[role=dialog]"));
        Assert.Equal(0, events);
    }

    [Fact]
    public void Closing_a_partial_selection_starts_a_fresh_range_next_time()
    {
        var start = new DateTime(2024, 2, 10);
        var cut = RenderComponent<TwDateRangePicker>(p => p
            .Add(c => c.StartDate, start).Add(c => c.EndDate, start));
        cut.Find("button[aria-haspopup=dialog]").Click();
        cut.Find($"button[aria-label='{start:dddd, MMMM d, yyyy}']").Click();
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Done").Click();
        cut.Find("button[aria-haspopup=dialog]").Click();
        cut.Find($"button[aria-label='{start.AddDays(2):dddd, MMMM d, yyyy}']").Click();
        Assert.Contains("1 days", cut.Find("button[aria-haspopup=dialog]").TextContent);
        Assert.NotEmpty(cut.FindAll("[role=dialog]"));
    }
}
