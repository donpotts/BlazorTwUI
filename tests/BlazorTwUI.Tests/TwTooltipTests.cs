using BlazorTwUI.Components.UI;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwTooltipTests : TestContext
{
    [Theory]
    [InlineData("top", "bottom-full")]
    [InlineData("bottom", "top-full")]
    [InlineData("left", "right-full")]
    [InlineData("right", "left-full")]
    [InlineData("unknown", "bottom-full")]
    public void Bubble_has_a_stable_unique_id_and_preserves_placement(string placement, string expectedClass)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var first = RenderComponent<TwTooltip>(p => p.Add(c => c.Text, "Helpful").Add(c => c.Placement, placement));
        var bubble = first.Find("[role=tooltip]");
        var id = bubble.GetAttribute("id");
        Assert.False(string.IsNullOrWhiteSpace(id));
        Assert.Contains(expectedClass, bubble.ClassList);
        first.Render();
        Assert.Equal(id, first.Find("[role=tooltip]").GetAttribute("id"));
        var second = RenderComponent<TwTooltip>();
        Assert.NotEqual(id, second.Find("[role=tooltip]").GetAttribute("id"));
    }
}
