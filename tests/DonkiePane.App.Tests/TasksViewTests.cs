using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DonkiePane.Tasks;

namespace DonkiePane.App.Tests;

/// <summary>
/// Verwijderen ongedaan maken en het toetsenbord in een takenpane. Het venster staat buiten beeld; toetsen gaan
/// rechtstreeks naar het vinkje, dus er wordt niets op het scherm geklikt of getypt.
/// </summary>
[Collection("WPF-vensters")]
public sealed class TasksViewTests : TempData
{
    private sealed class Stage(TasksView view, LocalTaskProvider provider)
    {
        public TasksView View { get; } = view;
        public ItemsControl Open { get; } = (ItemsControl)view.FindName("OpenList");
        public ItemsControl Completed { get; } = (ItemsControl)view.FindName("CompletedList");
        public UIElement UndoBar { get; } = (UIElement)view.FindName("UndoBar");
        public IEnumerable<string> Shown => Open.Items.OfType<TaskRow>().Select(r => r.Title);
        public IEnumerable<string> Stored => TaskOrdering.Ordered(provider.GetTasksAsync("lijst").Result).Select(t => t.Title);
        public TaskRow Row(string title) => Open.Items.OfType<TaskRow>().Single(r => r.Title == title);
        public string? Focused => ((Keyboard.FocusedElement as FrameworkElement)?.DataContext as TaskRow)?.Title;

        public CheckBox Check(string title)
        {
            Open.UpdateLayout();
            var presenter = (ContentPresenter)Open.ItemContainerGenerator.ContainerFromItem(Row(title));
            return (CheckBox)presenter.ContentTemplate.FindName("Check", presenter);
        }

        public void Press(Key key)
        {
            var target = Keyboard.FocusedElement;
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(View)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
            Pump();
        }
    }

    private static void Pump(int milliseconds = 60)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private void Run(Action<Stage> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var theme = (ResourceDictionary)Application.LoadComponent(new Uri("/DonkiePane;component/Theme.xaml", UriKind.Relative));
            app.Resources.MergedDictionaries.Add(theme);
            Window? window = null;
            try
            {
                var provider = new LocalTaskProvider(new TaskStore(Path.Combine(Dir, "tasks.json")));
                foreach (var (title, index) in new[] { "Een", "Twee", "Drie" }.Select((t, i) => (t, i)))
                    provider.AddAsync("lijst", new TaskItem { Title = title, SortOrder = index }).Wait();
                var view = new TasksView(provider, "lijst");
                window = new Window
                {
                    Content = view, Left = -32000, Top = -32000, Width = 320, Height = 400,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                };
                window.Show();
                Pump();
                test(new Stage(view, provider));
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                window?.Close();
                app.Resources.MergedDictionaries.Remove(theme);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception("Fout op de UI-thread: " + error, error);
    }

    [Fact]
    public void A_deleted_task_can_be_brought_back_and_never_left_the_source() => Run(s =>
    {
        _ = s.View.DeleteAsync(s.Row("Twee").Task);
        Pump();
        Assert.Equal(["Een", "Drie"], s.Shown);
        Assert.Equal(Visibility.Visible, s.UndoBar.Visibility);
        Assert.Equal(["Een", "Twee", "Drie"], s.Stored);

        _ = s.View.UndoDeleteAsync();
        Pump();
        Assert.Equal(["Een", "Twee", "Drie"], s.Shown); // op dezelfde plek
        Assert.Equal(Visibility.Collapsed, s.UndoBar.Visibility);
    });

    [Fact]
    public void Deleting_the_next_task_makes_the_previous_one_final() => Run(s =>
    {
        _ = s.View.DeleteAsync(s.Row("Een").Task);
        Pump();
        _ = s.View.DeleteAsync(s.Row("Twee").Task);
        Pump();
        Assert.Equal(["Twee", "Drie"], s.Stored);

        _ = s.View.UndoDeleteAsync();
        Pump();
        Assert.Equal(["Twee", "Drie"], s.Shown);
    });

    [Fact]
    public void Leaving_the_pane_or_the_app_finishes_the_delete() => Run(s =>
    {
        _ = s.View.DeleteAsync(s.Row("Een").Task);
        s.View.CommitDeleteOnExit()!.Wait(TimeSpan.FromSeconds(3));
        Assert.Equal(["Twee", "Drie"], s.Stored);
        Assert.Null(s.View.CommitDeleteOnExit());
        Pump();

        _ = s.View.DeleteAsync(s.Row("Twee").Task);
        Window.GetWindow(s.View)!.Content = null; // een ander tabblad
        Pump();
        Assert.Equal(["Drie"], s.Stored);
    });

    [Fact]
    public void The_keyboard_can_edit_move_and_delete_and_stays_in_the_list() => Run(s =>
    {
        s.Check("Een").Focus();
        Assert.Equal("Een", s.Focused);

        s.Press(Key.F2);
        Assert.IsType<TextBox>(Keyboard.FocusedElement);
        ((TextBox)Keyboard.FocusedElement).Text = "Eerste";
        s.Press(Key.Enter);
        Assert.Equal(["Eerste", "Twee", "Drie"], s.Stored);
        Assert.Equal("Eerste", s.Focused);
        Assert.IsType<CheckBox>(Keyboard.FocusedElement);

        _ = s.View.MoveByKeyAsync(s.Row("Eerste"), up: false);
        Pump();
        Assert.Equal(["Twee", "Eerste", "Drie"], s.Shown);
        Assert.Equal("Eerste", s.Focused);
        _ = s.View.MoveByKeyAsync(s.Row("Twee"), up: true); // staat al bovenaan
        _ = s.View.MoveByKeyAsync(s.Row("Eerste"), up: true);
        Pump();
        Assert.Equal(["Eerste", "Twee", "Drie"], s.Shown);

        s.Press(Key.Delete);
        Assert.Equal(["Twee", "Drie"], s.Shown);
        Assert.Equal("Twee", s.Focused); // wat nu op zijn plek staat
    });

    [Fact]
    public void Tab_and_arrows_reach_the_tasks() => Run(s =>
    {
        s.View.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        Assert.Same(s.View.FindName("NewTaskBox"), Keyboard.FocusedElement);

        ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Assert.Equal("Een", s.Focused);
        ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Down));
        Assert.Equal("Twee", s.Focused);
    });

    [Fact]
    public void Checking_off_by_keyboard_goes_on_to_the_next_task() => Run(s =>
    {
        var check = s.Check("Een");
        check.Focus();
        check.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); // wat de spatiebalk doet
        Pump();

        Assert.Equal(["Twee", "Drie"], s.Shown);
        Assert.Equal("Twee", s.Focused);
    });

    [Fact]
    public void A_screen_reader_hears_the_task_and_the_buttons() => Run(s =>
    {
        Assert.Equal("Een", UIElementAutomationPeer.CreatePeerForElement(s.Check("Een")).GetName());
        var refresh = (Button)s.View.FindName("RefreshButton");
        Assert.Equal((string)refresh.ToolTip, UIElementAutomationPeer.CreatePeerForElement(refresh).GetName());
    });

    [Fact]
    public void A_row_shows_the_deadline_and_the_planned_day_apart()
    {
        var today = DueDates.Today;
        var both = new TaskRow(new TaskItem { Title = "Aangifte", DueDate = today.AddDays(1), PlannedDate = today.AddDays(-1) });
        Assert.Contains(" · ", both.DueText);
        Assert.StartsWith("Aangifte, ", both.SpokenText);
        Assert.False(both.IsOverdue); // de deadline telt
        Assert.True(new TaskRow(new TaskItem { PlannedDate = today.AddDays(-1) }).IsOverdue);
        Assert.False(new TaskRow(new TaskItem()).HasDueDate);
    }
}
