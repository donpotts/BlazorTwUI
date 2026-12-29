using BlazorTwUI.Components.UI;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwFeatureCardTests : TestContext
{
    [Theory]
    [InlineData(null)]
    [InlineData("Read more")]
    public void Missing_callback_hides_the_entire_action_footer(string? label)
    {
        var cut = RenderComponent<TwFeatureCard>(p =>
        {
            p.Add(c => c.Title, "Feature");
            if (label is not null) p.Add(c => c.LinkText, label);
        });

        Assert.Equal("Feature", cut.Find("h4").TextContent.Trim());
        Assert.Empty(cut.FindAll("button"));
        Assert.Empty(cut.FindAll(".border-t"));
    }

    [Fact]
    public void Callback_keeps_the_default_action_and_receives_the_click()
    {
        MouseEventArgs? received = null;
        var cut = RenderComponent<TwFeatureCard>(p =>
            p.Add(c => c.OnClick, args => received = args));
        var args = new MouseEventArgs { Detail = 2 };

        Assert.Equal("Explore feature", cut.Find("button span").TextContent);
        cut.Find("button").Click(args);

        Assert.Same(args, received);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public void Blank_label_still_hides_the_action_with_a_callback(string? label)
    {
        var cut = RenderComponent<TwFeatureCard>(p => p
            .Add(c => c.LinkText, label)
            .Add(c => c.OnClick, () => { }));

        Assert.Empty(cut.FindAll("button"));
        Assert.Empty(cut.FindAll(".border-t"));
    }
}
