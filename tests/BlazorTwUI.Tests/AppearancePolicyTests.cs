using BlazorTwUI.Models;
using Xunit;

namespace BlazorTwUI.Tests;

public class AppearancePolicyTests
{
    private static AppearanceRule Viewer() => new()
    {
        Role = "Viewer",
        Locks = { [AppearanceFacet.Look] = "fluent", [AppearanceFacet.Mode] = "light" }
    };

    private static AppearanceRule Editor() => new()
    {
        Role = "Editor",
        Allowed = { [AppearanceFacet.Look] = ["fluent", "material"] }
    };

    private static AppearanceRule Free() => new() { Role = "Manager" };

    [Fact]
    public void A_free_person_may_choose_anything_valid()
    {
        var eff = AppearancePolicy.Resolve([Free()]);
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Look = "glass", Mode = "dark", Accent = "rose" }, eff));
    }

    [Fact]
    public void A_person_with_no_roles_is_free_not_locked_out()
    {
        var eff = AppearancePolicy.Resolve([]);
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Look = "material" }, eff));
    }

    [Fact]
    public void A_locked_facet_refuses_any_other_value_and_names_the_role()
    {
        var eff = AppearancePolicy.Resolve([Viewer()]);
        var problems = AppearancePolicy.Validate(new AppearanceChoice { Look = "glass", Mode = "light" }, eff);
        var p = Assert.Single(problems);
        Assert.Equal(AppearanceFacet.Look, p.Facet);
        Assert.Contains("Viewer role", p.Message);
        Assert.DoesNotContain("fluent", p.Message);   // plain words, not keys
    }

    [Fact]
    public void A_limited_facet_allows_only_the_listed_values()
    {
        var eff = AppearancePolicy.Resolve([Editor()]);
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Look = "material" }, eff));
        Assert.Single(AppearancePolicy.Validate(new AppearanceChoice { Look = "glass" }, eff));
    }

    [Fact]
    public void A_lock_in_any_role_wins_over_a_free_role()
    {
        var eff = AppearancePolicy.Resolve([Free(), Viewer()]);
        Assert.True(eff.IsLocked(AppearanceFacet.Look));
        Assert.Single(AppearancePolicy.Validate(new AppearanceChoice { Look = "twui", Mode = "light" }, eff));
    }

    [Fact]
    public void Allowed_lists_are_combined_across_roles()
    {
        var a = new AppearanceRule { Role = "A", Allowed = { [AppearanceFacet.Look] = ["fluent"] } };
        var b = new AppearanceRule { Role = "B", Allowed = { [AppearanceFacet.Look] = ["glass"] } };
        var eff = AppearancePolicy.Resolve([a, b]);
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Look = "glass" }, eff));
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Look = "fluent" }, eff));
        Assert.Single(AppearancePolicy.Validate(new AppearanceChoice { Look = "material" }, eff));
    }

    [Fact]
    public void A_role_that_limits_nothing_leaves_the_facet_free_for_the_person()
    {
        var eff = AppearancePolicy.Resolve([Editor(), Free()]);
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Look = "glass" }, eff));
    }

    [Theory]
    [InlineData("neon")]
    [InlineData("")]
    [InlineData("fluent; background:url(x)")]
    public void An_unknown_look_is_refused_even_when_nothing_is_locked(string look)
    {
        var eff = AppearancePolicy.Resolve([Free()]);
        Assert.NotEmpty(AppearancePolicy.Validate(new AppearanceChoice { Look = look }, eff));
    }

    [Theory]
    [InlineData("0.0001")]
    [InlineData("9")]
    [InlineData("big")]
    public void Text_size_must_be_one_of_the_steps(string size)
    {
        var eff = AppearancePolicy.Resolve([Free()]);
        Assert.NotEmpty(AppearancePolicy.Validate(new AppearanceChoice { TextScale = size }, eff));
    }

    [Theory]
    [InlineData("#10b981", true)]
    [InlineData("#10b98", false)]
    [InlineData("#zzzzzz", false)]
    [InlineData("red;}", false)]
    [InlineData("url(javascript:1)", false)]
    public void A_custom_accent_is_a_six_digit_hex_and_nothing_else(string value, bool ok)
    {
        var eff = AppearancePolicy.Resolve([Free()]);
        var problems = AppearancePolicy.Validate(new AppearanceChoice { Accent = value }, eff);
        Assert.Equal(ok, problems.Count == 0);
    }

    [Fact]
    public void A_custom_accent_is_refused_when_the_role_limits_accents()
    {
        var r = new AppearanceRule { Role = "Kiosk", Allowed = { [AppearanceFacet.Accent] = ["teal"] } };
        var eff = AppearancePolicy.Resolve([r]);
        Assert.NotEmpty(AppearancePolicy.Validate(new AppearanceChoice { Accent = "#112233" }, eff));
        Assert.Empty(AppearancePolicy.Validate(new AppearanceChoice { Accent = "teal" }, eff));
    }

    [Fact]
    public void Apply_forces_locks_and_replaces_a_value_that_a_changed_rule_no_longer_permits()
    {
        var eff = AppearancePolicy.Resolve([Viewer(), Editor()]);
        var saved = new AppearanceChoice { Look = "glass", Mode = "dark", Accent = "rose" };
        var shown = AppearancePolicy.Apply(saved, eff, new AppearanceChoice());
        Assert.Equal("fluent", shown.Look);   // locked
        Assert.Equal("light", shown.Mode);    // locked
        Assert.Equal("rose", shown.Accent);   // still allowed
    }

    [Fact]
    public void Apply_with_nothing_saved_uses_the_workspace_default()
    {
        var eff = AppearancePolicy.Resolve([Free()]);
        var shown = AppearancePolicy.Apply(null, eff, new AppearanceChoice { Look = "material", Density = "compact" });
        Assert.Equal("material", shown.Look);
        Assert.Equal("compact", shown.Density);
    }

    [Fact]
    public void Offer_lists_exactly_what_the_screen_should_show()
    {
        var eff = AppearancePolicy.Resolve([Editor()]);
        Assert.Equal(["fluent", "material"], eff.Offer(AppearanceFacet.Look));
        var locked = AppearancePolicy.Resolve([Viewer()]);
        Assert.Equal(["fluent"], locked.Offer(AppearanceFacet.Look));
        Assert.Equal(AppearanceCatalog.Densities, AppearancePolicy.Resolve([Free()]).Offer(AppearanceFacet.Density));
    }

    [Fact]
    public void Every_value_has_plain_words_with_no_code_names()
    {
        foreach (var facet in AppearanceCatalog.Facets)
        {
            Assert.DoesNotContain('_', AppearanceWords.Facet(facet));
            foreach (var v in AppearanceCatalog.ValidValues(facet))
            {
                var words = AppearanceWords.Value(facet, v);
                Assert.False(string.IsNullOrWhiteSpace(words));
                Assert.DoesNotContain('_', words);
                Assert.False(words.Any(char.IsUpper) && words == words.ToUpperInvariant() && words.Length > 3, words);
            }
        }
        Assert.Equal("Clean and crisp", AppearanceWords.Value(AppearanceFacet.Look, "twui"));
    }
}
