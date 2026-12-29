using BlazorTwUI.Components.UI;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwSegmentedTests : TestContext
{
    [Fact]
    public void Options_have_44px_targets_12px_badges_and_emit_only_changed_values()
    {
        var changed = new List<string>();
        var items = new[]
        {
            new TwSegmented.SegmentItem("day", "Day", Badge: "7"),
            new TwSegmented.SegmentItem("week", "Week", Badge: "30")
        };
        var cut = RenderComponent<TwSegmented>(p => p
            .Add(c => c.Items, items)
            .Add(c => c.Value, "day")
            .Add(c => c.ValueChanged, value => changed.Add(value))
            .Add(c => c.FullWidth, true));

        var options = cut.FindAll("[role=radio]");
        Assert.All(options, option =>
        {
            Assert.Contains("min-h-[44px]", option.ClassList);
            Assert.Contains("min-w-[44px]", option.ClassList);
        });
        Assert.All(cut.FindAll(".rounded-full"), badge =>
        {
            Assert.Contains("text-xs", badge.ClassList);
            Assert.DoesNotContain("text-[10px]", badge.ClassList);
        });
        Assert.Contains("w-full", cut.Find("[role=radiogroup]").ClassList);
        Assert.Contains("flex-1", options[0].ClassList);

        options[0].Click();
        Assert.Empty(changed);
        cut.FindAll("[role=radio]")[1].Click();
        Assert.Equal(new[] { "week" }, changed);
        Assert.Contains("bg-white", cut.FindAll("[role=radio]")[1].ClassList);
    }
}
