using BlazorTwUI.Components.UI;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwNumericTests : TestContext
{
    [Fact]
    public void Label_helper_and_required_are_connected_to_number_input()
    {
        var cut = RenderComponent<TwNumeric>(p => p.Add(c => c.Label, "Quantity")
            .Add(c => c.HelperText, "Units to order").Add(c => c.Required, true));
        var input = cut.Find("input");
        Assert.Equal(input.Id, cut.Find("label").GetAttribute("for"));
        Assert.False(string.IsNullOrEmpty(input.Id));
        Assert.NotNull(input.GetAttribute("required"));
        Assert.Equal("Units to order", cut.Find("#" + input.GetAttribute("aria-describedby")).TextContent);
    }

    [Fact]
    public void Step_clamps_to_bounds_and_invalid_input_does_not_change_value()
    {
        double? changed = null;
        var cut = RenderComponent<TwNumeric>(p => p.Add(c => c.Value, 9.5).Add(c => c.Max, 10)
            .Add(c => c.Step, 2).Add(c => c.ValueChanged, v => changed = v));
        cut.Find("[aria-label='Increase value']").Click();
        Assert.Equal(10, changed);
        changed = null;
        cut.Find("input").Change("not a number");
        Assert.Null(changed);
    }

    [Fact]
    public void Helper_without_visible_label_is_available_to_the_input()
    {
        var cut = RenderComponent<TwNumeric>(p => p.Add(c => c.HelperText, "Units to order"));
        var describedBy = cut.Find("input").GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrEmpty(describedBy));
        Assert.Equal("Units to order", cut.Find("#" + describedBy).TextContent);
    }

    [Fact]
    public void Disabled_blocks_both_buttons_and_numeric_input()
    {
        var cut = RenderComponent<TwNumeric>(p => p.Add(c => c.Disabled, true));
        Assert.All(cut.FindAll("button,input"), element => Assert.NotNull(element.GetAttribute("disabled")));
    }
}
