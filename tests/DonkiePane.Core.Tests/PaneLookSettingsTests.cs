using System.Text.Json;
using DonkiePane.Core;

namespace DonkiePane.Core.Tests;

public sealed class PaneLookSettingsTests
{
    [Fact]
    public void Defaults_are_calm_with_some_transparency_and_no_pattern()
    {
        var pane = new Pane();

        Assert.Null(pane.CustomColor);
        Assert.False(pane.ShowPattern);
        Assert.Equal(Pane.DefaultOpacity, pane.EffectiveOpacity());
        Assert.Equal(Pane.DefaultOpacity, new Layout().EffectiveOpacity);
        Assert.False(pane.HasOwnColors); // een nieuw pane volgt Instellingen → Uiterlijk
    }

    [Theory]
    [InlineData(5.0, 1.0)]
    [InlineData(-3.0, Pane.MinOpacity)]
    [InlineData(0.0, Pane.MinOpacity)]
    [InlineData(0.5, 0.5)]
    [InlineData(double.NaN, Pane.DefaultOpacity)]
    public void Opacity_is_kept_within_readable_limits(double stored, double expected)
    {
        Assert.Equal(expected, new Pane { Opacity = stored }.EffectiveOpacity());
        Assert.Equal(expected, new Pane().EffectiveOpacity(stored));   // ook de standaard uit Instellingen
        Assert.Equal(expected, new Layout { Opacity = stored }.EffectiveOpacity);
    }

    [Fact]
    public void A_pane_without_its_own_transparency_follows_the_standard()
    {
        Assert.Equal(0.4, new Pane().EffectiveOpacity(0.4));
        Assert.Equal(0.9, new Pane { Opacity = 0.9 }.EffectiveOpacity(0.4));
    }

    [Theory]
    [InlineData("", null, null, false)]
    [InlineData("blauw", null, null, true)]
    [InlineData("", "#2F9E6B", null, true)]
    [InlineData("", null, 0.5, true)]
    public void A_pane_has_own_colors_once_it_chooses_a_theme_color_or_transparency(string theme, string? color, double? opacity, bool own)
    {
        var pane = new Pane { Theme = theme, CustomColor = color, Opacity = opacity };
        Assert.Equal(own, pane.HasOwnColors);

        pane.FollowStandardColors();
        Assert.False(pane.HasOwnColors);
    }

    [Fact]
    public void An_old_file_without_the_new_fields_still_loads_with_the_defaults()
    {
        var pane = JsonSerializer.Deserialize<Pane>("""{"Title":"Oud","Theme":"klassiek-rood"}""")!;

        Assert.Equal("klassiek-rood", pane.Theme);
        Assert.Null(pane.Opacity);
        Assert.Equal(Pane.DefaultOpacity, pane.EffectiveOpacity());
        Assert.False(pane.ShowPattern);
    }

    [Fact]
    public void A_pane_that_follows_the_standard_writes_no_transparency_so_an_older_version_can_still_read_it()
    {
        var json = JsonSerializer.Serialize(new Pane());

        Assert.DoesNotContain("\"Opacity\"", json);
    }

    [Fact]
    public void Upgrading_an_old_layout_lets_panes_on_the_old_default_follow_the_standard()
    {
        var layout = JsonSerializer.Deserialize<Layout>("""
            {"Version":1,"Panes":[{"Title":"A","Opacity":0.7},{"Title":"B","Opacity":0.5,"Theme":"blauw"}]}
            """)!;

        Assert.True(LayoutEditor.Upgrade(layout));

        Assert.Equal(Layout.CurrentVersion, layout.Version);
        Assert.Null(layout.Panes[0].Opacity);        // zag er al zo uit: volgt voortaan Instellingen
        Assert.Equal(0.5, layout.Panes[1].Opacity);  // zelf gekozen: blijft
        Assert.Equal("blauw", layout.Panes[1].Theme);
        Assert.Equal(Pane.DefaultOpacity, layout.EffectiveOpacity); // en het ziet er hetzelfde uit

        // Eén keer: daarna kiest iemand misschien zelf 30% voor één pane, en dat blijft zo.
        layout.Panes[0].Opacity = Pane.DefaultOpacity;
        Assert.False(LayoutEditor.Upgrade(layout));
        Assert.Equal(Pane.DefaultOpacity, layout.Panes[0].Opacity);
    }

    [Fact]
    public void Repair_upgrades_an_old_layout()
    {
        var layout = new Layout { Version = 1, Panes = [new Pane { Opacity = Pane.DefaultOpacity }] };

        Assert.True(LayoutEditor.Repair(layout));

        Assert.Null(layout.Panes[0].Opacity);
        Assert.False(LayoutEditor.Repair(layout));
    }

    [Fact]
    public void Colour_transparency_and_pattern_survive_saving_and_loading()
    {
        var pane = new Pane { CustomColor = "#2F9E6B", Opacity = 0.4, ShowPattern = true };

        var back = JsonSerializer.Deserialize<Pane>(JsonSerializer.Serialize(pane))!;

        Assert.Equal("#2F9E6B", back.CustomColor);
        Assert.Equal(0.4, back.Opacity);
        Assert.True(back.ShowPattern);
    }
}

public sealed class WelcomeShownTests
{
    [Fact]
    public void An_old_layout_without_the_flag_is_not_a_first_run()
    {
        var layout = JsonSerializer.Deserialize<Layout>("""{"Version":1,"Panes":[]}""")!;

        Assert.Null(layout.WelcomeShown);   // null = bestond al vóór het welkomstscherm: niet tonen
        Assert.NotEqual(false, layout.WelcomeShown);
    }

    [Fact]
    public void The_flag_survives_saving_and_loading()
    {
        var shown = new Layout { WelcomeShown = true };
        var pending = new Layout { WelcomeShown = false };

        Assert.True(JsonSerializer.Deserialize<Layout>(JsonSerializer.Serialize(shown))!.WelcomeShown);
        Assert.False(JsonSerializer.Deserialize<Layout>(JsonSerializer.Serialize(pending))!.WelcomeShown);
    }
}
