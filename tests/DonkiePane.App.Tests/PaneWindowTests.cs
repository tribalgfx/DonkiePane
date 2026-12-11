using System.Windows;
using System.Windows.Controls;
using DonkiePane.App;
using DonkiePane.Core;

namespace DonkiePane.App.Tests;

/// <summary>Een pane-venster wordt pas gebouwd als de app draait; een fout in het opbouwen of in het menu zou de hele app laten crashen.</summary>
[Collection("WPF-vensters")] // WPF heeft één Application per proces: vensters niet tegelijk vanaf verschillende threads bouwen
public sealed class PaneWindowTests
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

    [Fact]
    public void The_window_builds_and_the_menu_reflects_and_changes_the_look()
    {
        OnStaThread(() =>
        {
            var pane = new Pane { Title = "Test", Opacity = 0.5, ShowPattern = true };
            var changed = 0;
            var window = new PaneWindow(pane);
            window.PaneChanged += (_, _) => changed++;

            var transparency = (MenuItem)window.FindName("TransparencyMenu");
            var pattern = (MenuItem)window.FindName("PatternMenuItem");
            Assert.Equal(PaneThemes.TransparencySteps.Count + 2, transparency.Items.Count); // plus "Zoals in Instellingen" en een streep
            Assert.True(pattern.IsChecked);
            Assert.Equal("50%", transparency.Items.OfType<MenuItem>().Single(i => i.IsChecked).Header);

            // Alle opties staan binnen "Thema", niet los ernaast.
            var themeMenu = (MenuItem)window.FindName("ThemeMenu");
            Assert.Contains(transparency, themeMenu.Items.Cast<object>());
            Assert.Contains(pattern, themeMenu.Items.Cast<object>());
            Assert.Equal(9, ((ContextMenu)((FrameworkElement)window.FindName("TitleBar")).ContextMenu).Items.Count);

            // Een thema kiezen wist een eigen kleur en meldt de wijziging.
            pane.CustomColor = "#2F9E6B";
            var theme = themeMenu.Items.OfType<MenuItem>().Single(i => i.Tag is "blauw");
            theme.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(pane.CustomColor);
            Assert.Equal("blauw", pane.Theme);
            Assert.Equal(1, changed);
        });
    }

    [Fact]
    public void The_menu_offers_the_theme_and_transparency_from_settings_and_can_go_back_to_them()
    {
        OnStaThread(() =>
        {
            var pane = new Pane { Title = "Test", Theme = "groen", Opacity = 0.5 };
            var window = new PaneWindow(pane) { LookSettings = () => PaneStyle.Default with { Theme = "mosterd", Opacity = 0.8 } };
            var themeMenu = (MenuItem)window.FindName("ThemeMenu");
            var transparency = (MenuItem)window.FindName("TransparencyMenu");
            var standardTheme = (MenuItem)window.FindName("StandardThemeMenuItem");
            window.RefreshLook();
            ((ContextMenu)((FrameworkElement)window.FindName("TitleBar")).ContextMenu).RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));

            // Bovenaan staat wat Instellingen kiest, met de naam erbij; dit pane heeft een eigen keuze.
            Assert.Same(standardTheme, themeMenu.Items[0]);
            Assert.Equal(Loc.F("Zoals in Instellingen ({0})", Loc.T("Mosterd")), standardTheme.Header);
            Assert.False(standardTheme.IsChecked);
            Assert.True(themeMenu.Items.OfType<MenuItem>().Single(i => i.Tag is "groen").IsChecked);
            var standardTransparency = (MenuItem)transparency.Items[0];
            Assert.Equal(Loc.F("Zoals in Instellingen ({0})", "20%"), standardTransparency.Header);
            Assert.False(standardTransparency.IsChecked);

            // Terug naar de keuze uit Instellingen.
            pane.CustomColor = "#2F9E6B";
            standardTheme.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            standardTransparency.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.False(pane.HasOwnColors);
            Assert.True(standardTheme.IsChecked);
            Assert.True(((MenuItem)transparency.Items[0]).IsChecked);
            Assert.DoesNotContain(themeMenu.Items.OfType<MenuItem>(), i => i.Tag is string && i.IsChecked);
            Assert.DoesNotContain(transparency.Items.OfType<MenuItem>(), i => i.Tag is int && i.IsChecked);
        });
    }

    [Fact]
    public void An_icons_pane_can_switch_view_and_sorting()
    {
        OnStaThread(() =>
        {
            var pane = new Pane { Title = "Test" };
            var window = new PaneWindow(pane);
            var viewChanged = 0;
            var changed = 0;
            window.ViewChanged += (_, _) => viewChanged++;
            window.PaneChanged += (_, _) => changed++;

            var viewMenu = (MenuItem)window.FindName("ViewMenu");
            var sortMenu = (MenuItem)window.FindName("SortMenu");
            Assert.Equal(Visibility.Visible, viewMenu.Visibility);
            MenuItem[] Sizes() => viewMenu.Items.OfType<MenuItem>().Where(m => m.Tag is IconSize).ToArray();
            Assert.Equal(3, Sizes().Length);
            Assert.Equal(4, sortMenu.Items.Count);
            Assert.True(((MenuItem)viewMenu.Items[0]).IsChecked);  // grote iconen
            Assert.True(((MenuItem)sortMenu.Items[0]).IsChecked);  // eigen volgorde

            ((MenuItem)viewMenu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ((MenuItem)sortMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Equal(IconSize.List, pane.IconSize);
            Assert.Equal(ItemSortOrder.Name, pane.SortBy);
            Assert.Equal((2, 2), (viewChanged, changed));
            // Het vinkje staat nu bij de nieuwe keuze, en alleen daar.
            Assert.Equal([2], Sizes().Select((m, i) => (m, i)).Where(x => x.m.IsChecked).Select(x => x.i));
            Assert.Equal([1], sortMenu.Items.Cast<MenuItem>().Select((m, i) => (m, i)).Where(x => x.m.IsChecked).Select(x => x.i));
        });
    }

    [Fact]
    public void Icon_size_and_names_are_set_per_pane()
    {
        OnStaThread(() =>
        {
            var pane = new Pane { Title = "Test" };
            var window = new PaneWindow(pane);
            var viewChanged = 0;
            window.ViewChanged += (_, _) => viewChanged++;
            var viewMenu = (MenuItem)window.FindName("ViewMenu");
            MenuItem Item(string header) => viewMenu.Items.OfType<MenuItem>().Single(m => (string)m.Header == Loc.T(header));
            void Click(string header) => Item(header).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.False(Item("Standaardgrootte").IsEnabled); // nog de grootte van de weergave
            Click("Grotere iconen");
            Assert.Equal(64, pane.IconPixels);
            Click("Kleinere iconen");
            Assert.Null(pane.IconPixels); // terug op 48: de standaard, dus niets eigens meer
            Click("Kleinere iconen");
            Assert.Equal(40, pane.IconPixels);
            Assert.True(Item("Standaardgrootte").IsEnabled);

            Assert.True(Item("Namen tonen").IsChecked);
            Click("Namen tonen");
            Assert.False(pane.ShowNames);
            Assert.False(Item("Namen tonen").IsChecked);

            // Een andere weergave kiezen zet de eigen grootte terug; een lijst heeft de namen altijd.
            viewMenu.Items.OfType<MenuItem>().Single(m => m.Tag is IconSize.List).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(pane.IconPixels);
            Assert.DoesNotContain(viewMenu.Items.OfType<MenuItem>(), m => (string)m.Header == Loc.T("Namen tonen"));
            Assert.Equal(5, viewChanged);
        });
    }

    [Fact]
    public void A_tasks_pane_has_no_view_or_sort_menu()
    {
        OnStaThread(() =>
        {
            var window = new PaneWindow(new Pane { Kind = PaneKind.Tasks, Title = "Taken" });
            Assert.Equal(Visibility.Collapsed, ((MenuItem)window.FindName("ViewMenu")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((MenuItem)window.FindName("SortMenu")).Visibility);
        });
    }

    [Fact]
    public void A_pane_has_no_maximize_style_so_windows_snap_cannot_make_it_full_screen()
    {
        OnStaThread(() =>
        {
            var window = new PaneWindow(new Pane { Title = "Test" });
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            bool Maximizable() => ((long)GetWindowLongPtr(hwnd, -16) & 0x00010000) != 0; // GWL_STYLE, WS_MAXIMIZEBOX
            var roll = (Button)window.FindName("RollButton");

            Assert.False(Maximizable());
            roll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // oprollen: WPF zet de vensterstijl opnieuw
            roll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // en weer uitrollen (weer vergrootbaar)
            Assert.Equal(ResizeMode.CanResize, window.ResizeMode);
            Assert.False(Maximizable());
            window.Close();
        });
    }

    [Fact]
    public void A_locked_pane_cannot_be_resized_and_the_menu_toggles_the_lock()
    {
        OnStaThread(() =>
        {
            var pane = new Pane { Title = "Test", IsLocked = true };
            var window = new PaneWindow(pane);
            var changed = 0;
            window.PaneChanged += (_, _) => changed++;
            var lockItem = (MenuItem)window.FindName("LockMenuItem");
            var roll = (Button)window.FindName("RollButton");
            ((ContextMenu)((FrameworkElement)window.FindName("TitleBar")).ContextMenu).RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));

            Assert.True(lockItem.IsChecked);
            Assert.Equal(ResizeMode.NoResize, window.ResizeMode);
            roll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // oprollen
            roll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // en weer uitrollen: nog steeds vast
            Assert.Equal(ResizeMode.NoResize, window.ResizeMode);

            lockItem.IsChecked = false; // zoals een klik op een aanvinkbaar menu-item
            lockItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.False(pane.IsLocked);
            Assert.Equal(ResizeMode.CanResize, window.ResizeMode);
            Assert.Equal(3, changed);
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
}
