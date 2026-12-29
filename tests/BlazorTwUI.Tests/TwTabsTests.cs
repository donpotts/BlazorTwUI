using BlazorTwUI.Components.UI;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwTabsTests : TestContext
{
    [Fact]
    public void Tabs_expose_selection_and_panel_relationships_and_ignore_reselection()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var changes = new List<string>();
        var tabs = new[] { new TwTabs.TabDefinition("day", "Day"), new TwTabs.TabDefinition("week", "Week", Badge: "30") };
        var cut = RenderComponent<TwTabs>(p => p.Add(c => c.Tabs, tabs)
            .Add(c => c.ActiveTabKey, "day").Add(c => c.ActiveTabKeyChanged, value => changes.Add(value)));

        var headers = cut.FindAll("[role=tab]");
        Assert.Equal(2, headers.Count);
        Assert.Equal("true", headers[0].GetAttribute("aria-selected"));
        Assert.Equal("false", headers[1].GetAttribute("aria-selected"));
        Assert.Equal("0", headers[0].GetAttribute("tabindex"));
        Assert.Equal("-1", headers[1].GetAttribute("tabindex"));
        var panel = cut.Find("[role=tabpanel]");
        Assert.Equal(panel.Id, headers[0].GetAttribute("aria-controls"));
        Assert.Equal(headers[0].Id, panel.GetAttribute("aria-labelledby"));

        headers[0].Click();
        Assert.Empty(changes);
        cut.FindAll("[role=tab]")[1].Click();
        Assert.Equal(new[] { "week" }, changes);
    }

    [Fact]
    public void Missing_selection_gives_the_first_tab_a_keyboard_entry_point()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<TwTabs>(p => p.Add(c => c.Tabs,
            new[] { new TwTabs.TabDefinition("a", "Alpha"), new TwTabs.TabDefinition("b", "Beta") }));
        Assert.Equal("0", cut.FindAll("[role=tab]")[0].GetAttribute("tabindex"));
    }
}
