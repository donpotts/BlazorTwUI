using BlazorTwUI.Components.UI;
using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwSelectTests : TestContext
{
    [Fact]
    public void Label_helper_and_required_are_associated_with_the_select()
    {
        var cut = RenderComponent<TwSelect>(p => p
            .Add(c => c.Label, "Region")
            .Add(c => c.HelperText, "Used for delivery.")
            .Add(c => c.Required, true)
            .Add(c => c.ChildContent, Options()));

        var select = cut.Find("select");
        var id = select.GetAttribute("id");
        Assert.Equal(id, cut.Find("label").GetAttribute("for"));
        Assert.NotNull(select.GetAttribute("required"));
        var helper = cut.Find("p");
        Assert.Equal(helper.GetAttribute("id"), select.GetAttribute("aria-describedby"));
        Assert.Equal("Used for delivery.", helper.TextContent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_helper_and_label_are_omitted(string? text)
    {
        var cut = RenderComponent<TwSelect>(p => p
            .Add(c => c.Label, text)
            .Add(c => c.HelperText, text)
            .Add(c => c.AriaLabel, text));

        Assert.Empty(cut.FindAll("label, p"));
        Assert.Null(cut.Find("select").GetAttribute("aria-describedby"));
        Assert.Null(cut.Find("select").GetAttribute("aria-label"));
        Assert.Null(cut.Find("select").GetAttribute("required"));
    }

    [Fact]
    public void Explicit_accessible_name_and_bound_value_work_with_existing_options()
    {
        string? changed = null;
        var cut = RenderComponent<TwSelect>(p => p
            .Add(c => c.Label, "Region")
            .Add(c => c.AriaLabel, "Delivery region")
            .Add(c => c.Value, "north")
            .Add(c => c.ValueChanged, value => changed = value)
            .Add(c => c.ChildContent, Options()));
        var select = cut.Find("select");
        Assert.Equal("Delivery region", select.GetAttribute("aria-label"));
        Assert.Null(select.GetAttribute("aria-labelledby"));
        Assert.Equal("north", select.GetAttribute("value"));
        select.Change("west");
        Assert.Equal("west", changed);
    }

    [Fact]
    public void Disabled_still_disables_the_native_select()
    {
        var cut = RenderComponent<TwSelect>(p => p.Add(c => c.Disabled, true));
        Assert.NotNull(cut.Find("select").GetAttribute("disabled"));
    }

    private static RenderFragment Options() => builder =>
    {
        builder.OpenElement(0, "option");
        builder.AddAttribute(1, "value", "north");
        builder.AddContent(2, "North");
        builder.CloseElement();
        builder.OpenElement(3, "option");
        builder.AddAttribute(4, "value", "west");
        builder.AddContent(5, "West");
        builder.CloseElement();
    };
}