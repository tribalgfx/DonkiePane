using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DonkiePane.App;
using DonkiePane.Core;

namespace DonkiePane.App.Tests;

/// <summary>
/// Het instellingenvenster wordt pas gebouwd als je het opent. Een fout in het opbouwen (bijvoorbeeld een schuifje dat
/// al een gebeurtenis afvuurt voordat de rest bestaat) zou dan de hele app laten crashen. Deze test bouwt het echt op.
/// </summary>
[Collection("WPF-vensters")] // WPF heeft één Application per proces: vensters niet tegelijk vanaf verschillende threads bouwen
public sealed class SettingsWindowTests : TempData
{
    private static void OnStaThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception("Fout op de UI-thread: " + error, error);
    }

    private TaskSourceHost NewHost() =>
        new(new DonkiePane.Tasks.Plugins.SourcesStore(SourcesPath), new DonkiePane.Tasks.Plugins.PluginLoadResult(),
            id => new DpapiSecretStore(id, SecretsDir), _ => Task.CompletedTask, new FakeLocal(), QueueDir);

    /// <summary>De app levert een standaardstijl voor vinkjes mee; het instellingenvenster bouwt daarop verder.</summary>
    private static void EnsureApplicationWithCheckBoxStyle()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (!app.Resources.Contains(typeof(CheckBox))) app.Resources[typeof(CheckBox)] = new Style(typeof(CheckBox));
    }

    [Fact]
    public void The_window_builds_and_shows_the_current_settings()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var layout = new Layout { SyncSeconds = 90, GridSize = 48, SnapToGrid = false, HideDesktopIcons = false };

            var window = new SettingsWindow(layout, () => { }, () => { }, host);

            Assert.Equal(90, window.FindName("SyncSlider") is Slider s ? s.Value : -1);
            Assert.Equal("1,5 min", ((TextBlock)window.FindName("SyncValue")).Text.Replace('.', ','));
            Assert.Equal(48, ((Slider)window.FindName("GridSlider")).Value);
            Assert.True(((CheckBox)window.FindName("DoubleClickBox")).IsChecked);
            Assert.False(((CheckBox)window.FindName("SnapBox")).IsChecked);
            Assert.False(((CheckBox)window.FindName("HideIconsBox")).IsChecked);
        });
    }

    [Fact]
    public void Opening_the_window_does_not_change_any_setting_because_the_sliders_fire_while_it_builds()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var saved = 0;
            var layout = new Layout { SyncSeconds = 120, GridSize = 24 };

            _ = new SettingsWindow(layout, () => saved++, () => { }, host);

            Assert.Equal(0, saved);                                    // niets bewaard
            Assert.Equal(120, layout.SyncSeconds);                     // niets overschreven door het opbouwen
            Assert.Equal(24, layout.GridSize);
            Assert.Equal(TimeSpan.FromSeconds(60), host.PollInterval); // en de bronnen kregen geen ander interval
        });
    }

    [Fact]
    public void Moving_the_sync_slider_saves_and_reaches_the_sources()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var saved = 0;
            var layout = new Layout();
            var window = new SettingsWindow(layout, () => saved++, () => { }, host);

            ((Slider)window.FindName("SyncSlider")).Value = 30;

            Assert.Equal(30, layout.SyncSeconds);
            Assert.Equal(TimeSpan.FromSeconds(30), host.PollInterval);
            Assert.True(saved >= 1);
            Assert.Equal("30 s", ((TextBlock)window.FindName("SyncValue")).Text);
        });
    }

    private static readonly string[] PageNames = ["PageLook", "PagePanes", "PageDesktop", "PageRules", "PageTasks", "PageGeneral"];

    [Fact]
    public void Each_item_in_the_sidebar_shows_only_its_own_page()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var window = new SettingsWindow(new Layout(), () => { }, () => { }, host);
            var nav = (ListBox)window.FindName("Nav");

            Assert.Equal(PageNames.Length, nav.Items.Count);
            for (var i = 0; i < PageNames.Length; i++)
            {
                nav.SelectedIndex = i;
                var visible = PageNames.Where(n => ((FrameworkElement)window.FindName(n)).Visibility == Visibility.Visible).ToList();
                Assert.Equal([PageNames[i]], visible);
            }
        });
    }

    [Fact]
    public void Grid_size_is_dimmed_instead_of_hidden_when_panes_do_not_snap()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var layout = new Layout { SnapToGrid = false };
            var window = new SettingsWindow(layout, () => { }, () => { }, host);
            var row = (Grid)window.FindName("GridSizeRow");

            Assert.False(row.IsEnabled);
            Assert.Equal(Visibility.Visible, row.Visibility);

            var snap = (CheckBox)window.FindName("SnapBox");
            snap.IsChecked = true;
            snap.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(layout.SnapToGrid);
            Assert.True(row.IsEnabled);
        });
    }

    [Fact]
    public void The_preview_follows_the_corners_and_the_color_mode()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var layout = new Layout { Appearance = AppTheme.Dark, CornerRadius = 4 };
            var window = new SettingsWindow(layout, () => { }, () => { }, host);
            var preview = (Border)window.FindName("PreviewPane");
            Assert.Equal(4, preview.CornerRadius.TopLeft);
            var dark = ((SolidColorBrush)preview.Background).Color;

            ((Slider)window.FindName("CornerSlider")).Value = 16;
            Assert.Equal(16, preview.CornerRadius.TopLeft);

            ((RadioButton)window.FindName("AppearanceLight")).IsChecked = true;
            Assert.Equal(AppTheme.Light, layout.Appearance);
            var light = ((SolidColorBrush)preview.Background).Color;
            Assert.True(light.R + light.G + light.B > dark.R + dark.G + dark.B); // lichter dan het donkere pane
        });
    }

    [Fact]
    public void Theme_and_transparency_for_all_panes_are_chosen_under_appearance()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var saved = 0;
            var looks = 0;
            var layout = new Layout { Theme = "blauw", Opacity = 0.6, Panes = [new Pane(), new Pane { Theme = "groen" }] };
            var window = new SettingsWindow(layout, () => saved++, () => { }, host, lookChanged: () => looks++);
            var chips = ((WrapPanel)window.FindName("ThemeChips")).Children.Cast<RadioButton>().ToList();
            var slider = (Slider)window.FindName("TransparencySlider");
            var preview = (Border)window.FindName("PreviewPane");

            // Het venster toont wat er staat, zonder iets te bewaren.
            Assert.Equal(PaneThemes.All.Select(t => t.Id), chips.Select(c => (string)c.Tag));
            Assert.Equal(["blauw"], chips.Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
            Assert.Equal(40, slider.Value);
            Assert.Equal("40%", ((TextBlock)window.FindName("TransparencyValue")).Text);
            Assert.Equal(Math.Round(0.6 * 255), ((SolidColorBrush)preview.Background).Color.A);
            Assert.Equal((0, 0), (saved, looks));

            // Een thema kiezen geldt voor de panes en het voorbeeld.
            var mustard = chips.Single(c => (string)c.Tag == "mosterd");
            mustard.IsChecked = true;
            Assert.Equal("mosterd", layout.Theme);
            Assert.Equal(1, looks);
            var title = ((SolidColorBrush)((Border)window.FindName("PreviewTitleBar")).Background).Color;
            Assert.True(PaneThemes.TryParseColor(PaneThemes.Get("mosterd").Title, out var expected));
            Assert.Equal((expected.R, expected.G, expected.B), (title.R, title.G, title.B));

            // De schuif zet de transparantie.
            slider.Value = 10;
            Assert.Equal(0.9, layout.Opacity, 6);
            Assert.Equal("10%", ((TextBlock)window.FindName("TransparencyValue")).Text);
            Assert.Equal(Math.Round(0.9 * 255), ((SolidColorBrush)preview.Background).Color.A);
            Assert.Equal(2, looks);
            Assert.True(saved >= 2);
        });
    }

    [Fact]
    public void Panes_with_their_own_colors_are_counted()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            using var host = NewHost();
            var layout = new Layout { Panes = [new Pane(), new Pane { Theme = "groen" }, new Pane { Opacity = 0.5 }] };
            var window = new SettingsWindow(layout, () => { }, () => { }, host);
            var panel = (FrameworkElement)window.FindName("OwnColorsPanel");

            Assert.Equal(Visibility.Visible, panel.Visibility);
            Assert.Equal(Loc.F("{0} panes hebben een eigen thema, kleur of transparantie en veranderen niet mee.", 2),
                ((TextBlock)window.FindName("OwnColorsText")).Text);

            var plain = new SettingsWindow(new Layout { Panes = [new Pane()] }, () => { }, () => { }, host);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)plain.FindName("OwnColorsPanel")).Visibility);
        });
    }

    /// <summary>
    /// Alleen om te bekijken: met omgevingsvariabele <c>DONKIEPANE_RENDER_DIR</c> komt er van elk onderdeel een PNG in
    /// die map (buiten beeld getekend, dus zonder iets op het scherm te tonen).
    /// </summary>
    [Fact]
    public void Every_page_renders()
    {
        OnStaThread(() =>
        {
            EnsureApplicationWithCheckBoxStyle();
            if (Environment.GetEnvironmentVariable("DONKIEPANE_RENDER_LANG") is { Length: > 0 } language) Loc.Use(language);
            using var host = NewHost();
            var layout = new Layout { SnapToGrid = false, CornerRadius = 12, Appearance = AppTheme.Light, Theme = "blauw", Opacity = 0.8 };
            layout.Panes.Add(new Pane { Theme = "groen" }); // zodat de melding over panes met een eigen thema te zien is
            layout.Rules.Add(new FileRule { Kind = RuleKind.Extension, Value = "pdf" });
            var window = new SettingsWindow(layout, () => { }, () => { }, host);
            var nav = (ListBox)window.FindName("Nav");

            var root = (FrameworkElement)window.Content;
            window.Content = null;
            foreach (var key in window.Resources.Keys) root.Resources[key] = window.Resources[key];
            var stage = new Border { Background = window.Background, Child = root, Width = window.Width, Height = window.Height };
            TextElement.SetForeground(stage, window.Foreground);
            TextElement.SetFontFamily(stage, window.FontFamily);
            TextElement.SetFontSize(stage, window.FontSize);

            for (var i = 0; i < nav.Items.Count; i++)
            {
                nav.SelectedIndex = i;
                var size = new Size(stage.Width, stage.Height);
                stage.Measure(size);
                stage.Arrange(new Rect(size));
                stage.UpdateLayout();
                Assert.True(((FrameworkElement)window.FindName(PageNames[i])).ActualHeight > 100);

                if (Environment.GetEnvironmentVariable("DONKIEPANE_RENDER_DIR") is not { Length: > 0 } dir) continue;
                var bitmap = new RenderTargetBitmap((int)(size.Width * 1.5), (int)(size.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
                bitmap.Render(stage);
                Directory.CreateDirectory(dir);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(dir, $"settings-{i + 1}-{PageNames[i]}.png"));
                encoder.Save(file);
            }
        });
    }
}
