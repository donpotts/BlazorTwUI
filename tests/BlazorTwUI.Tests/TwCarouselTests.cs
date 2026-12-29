using BlazorTwUI.Components.UI;
using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace BlazorTwUI.Tests;

public class TwCarouselTests : TestContext
{
    [Fact]
    public void Carousel_exposes_accessible_navigation_and_minimum_touch_targets()
    {
        var cut = RenderComponent<TwCarousel>(parameters =>
            parameters.Add(carousel => carousel.ChildContent, Slides("First", "Second", "Third")));

        var region = cut.Find("[role='region'][aria-roledescription='carousel']");
        Assert.Equal("Carousel", region.GetAttribute("aria-label"));

        foreach (var label in new[] { "Previous slide", "Next slide" })
        {
            var arrow = cut.Find($"button[aria-label='{label}']");
            Assert.Contains("h-11", arrow.ClassList);
            Assert.Contains("w-11", arrow.ClassList);
        }

        var indicators = cut.FindAll("button[aria-label^='Go to slide']");
        Assert.Equal(3, indicators.Count);
        Assert.All(indicators, indicator =>
        {
            Assert.Contains("h-11", indicator.ClassList);
            Assert.Contains("w-11", indicator.ClassList);
            Assert.Equal("true", indicator.QuerySelector("span")?.GetAttribute("aria-hidden"));
        });
        Assert.Single(indicators, indicator => indicator.GetAttribute("aria-current") == "true");

        var slides = cut.FindAll("[aria-roledescription='slide']");
        Assert.Equal(new[] { "1 of 3", "2 of 3", "3 of 3" }, slides.Select(slide => slide.GetAttribute("aria-label")));
    }

    [Fact]
    public void Inactive_slides_are_hidden_and_inert_as_navigation_changes()
    {
        var cut = RenderComponent<TwCarousel>(parameters =>
            parameters.Add(carousel => carousel.ChildContent, Slides("First", "Second", "Third")));

        var slides = cut.FindAll("[aria-roledescription='slide']");
        Assert.Equal("false", slides[0].GetAttribute("aria-hidden"));
        Assert.Null(slides[0].GetAttribute("inert"));
        Assert.Equal("true", slides[1].GetAttribute("aria-hidden"));
        Assert.NotNull(slides[1].GetAttribute("inert"));

        cut.Find("button[aria-label='Next slide']").Click();

        slides = cut.FindAll("[aria-roledescription='slide']");
        Assert.Equal(1, cut.Instance.ActiveIndex);
        Assert.Equal("true", slides[0].GetAttribute("aria-hidden"));
        Assert.NotNull(slides[0].GetAttribute("inert"));
        Assert.Equal("false", slides[1].GetAttribute("aria-hidden"));
        Assert.Null(slides[1].GetAttribute("inert"));
    }

    [Fact]
    public void Removing_slides_unregisters_them_and_clamps_the_active_index()
    {
        var cut = RenderComponent<TwCarousel>(parameters =>
            parameters.Add(carousel => carousel.ChildContent, Slides("First", "Second", "Third")));

        cut.Find("button[aria-label='Go to slide 3']").Click();
        Assert.Equal(2, cut.Instance.ActiveIndex);

        cut.SetParametersAndRender(parameters =>
            parameters.Add(carousel => carousel.ChildContent, Slides("First", "Second")));

        Assert.Equal(2, cut.Instance.TotalSlides);
        Assert.Equal(1, cut.Instance.ActiveIndex);
        Assert.Equal(new[] { "1 of 2", "2 of 2" },
            cut.FindAll("[aria-roledescription='slide']").Select(slide => slide.GetAttribute("aria-label")));

        cut.SetParametersAndRender(parameters =>
            parameters.Add(carousel => carousel.ChildContent, Slides("First", "Second", "Third")));

        Assert.Equal(3, cut.Instance.TotalSlides);
        Assert.Equal(1, cut.Instance.ActiveIndex);
        Assert.Equal(new[] { "1 of 3", "2 of 3", "3 of 3" },
            cut.FindAll("[aria-roledescription='slide']").Select(slide => slide.GetAttribute("aria-label")));
    }

    private static RenderFragment Slides(params string[] labels) => builder =>
    {
        var sequence = 0;
        foreach (var label in labels)
        {
            builder.OpenComponent<TwCarouselSlide>(sequence++);
            builder.AddAttribute(sequence++, nameof(TwCarouselSlide.ChildContent), (RenderFragment)(content =>
                content.AddContent(0, label)));
            builder.CloseComponent();
        }
    };
}
