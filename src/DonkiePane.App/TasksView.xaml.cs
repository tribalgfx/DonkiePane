using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DonkiePane.Tasks;

namespace DonkiePane.App;

/// <summary>
/// Inhoud van een taakpane. Alle wijzigingen gaan via de
/// <see cref="ITaskProvider"/>; de lijst wordt opnieuw opgebouwd zodra die
/// meldt dat de lijst veranderd is. Fouten van de bron (geen verbinding, niet
/// ingelogd) komen als melding onderin het pane te staan.
/// </summary>
public partial class TasksView : UserControl
{
    private const string TaskDataFormat = "DonkiePane.Task";

    private readonly ITaskProvider _provider;
    private readonly string _listId;
    private List<TaskItem> _tasks = [];
    private List<TaskRow> _openRows = [];
    private Point _dragStart;
    private List<TaskRow> _completedRows = [];
    private int _reloadRound; // alleen op de UI-thread

    // Verwijderen gaat pas echt naar de bron als "Ongedaan maken" voorbij is. Weghalen en later opnieuw toevoegen zou bij
    // een gekoppelde bron alles kwijtraken wat DonkiePane niet kent (notities, plek, subtaken).
    private readonly HashSet<string> _hidden = []; // niet tonen: wacht op verwijderen, of wordt net verwijderd
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private TaskItem? _pendingDelete;

    public TasksView(ITaskProvider provider, string listId)
    {
        InitializeComponent();
        _provider = provider;
        _listId = listId;
        RefreshButton.Visibility = provider is IRefreshableTaskProvider ? Visibility.Visible : Visibility.Collapsed;

        _undoTimer.Tick += async (_, _) => await CommitDeleteAsync();

        Loaded += async (_, _) =>
        {
            _provider.ListChanged += Provider_ListChanged;
            _provider.StatusChanged += Provider_StatusChanged;
            await ReloadAsync();
        };
        Unloaded += async (_, _) =>
        {
            _provider.ListChanged -= Provider_ListChanged;
            _provider.StatusChanged -= Provider_StatusChanged;
            await CommitDeleteAsync(); // een ander tabblad of het pane is weg: er is geen knop meer om op te klikken
        };
    }

    // Een bron als Google Taken meldt vanaf een achtergrondthread; het scherm bijwerken moet op de UI-thread.
    private void Provider_ListChanged(object? sender, string listId)
    {
        if (listId == _listId) Dispatcher.InvokeAsync(ReloadAsync);
    }

    private void Provider_StatusChanged(object? sender, TaskProviderStatus status)
    {
        if (status.ListId == _listId) Dispatcher.InvokeAsync(() => ShowStatus(status.Message));
    }

    private void ShowStatus(string? message)
    {
        StatusText.Text = message ?? "";
        StatusBar.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal async Task ReloadAsync()
    {
        // Meldingen kunnen kort na elkaar komen; een trager antwoord op een eerdere vraag mag de nieuwste lijst dan
        // niet overschrijven. Alleen de laatst gestarte ronde werkt het scherm bij.
        var round = ++_reloadRound;
        List<TaskItem> tasks;
        try
        {
            tasks = (await _provider.GetTasksAsync(_listId)).ToList();
        }
        catch (Exception ex) when (TaskErrors.IsHandled(ex))
        {
            // Ook een fout die geen melding van de bron is (een plug-in, een vergrendeld bestand): tonen, niet crashen.
            if (round == _reloadRound) ShowStatus(TaskErrors.Message(ex));
            return;
        }
        if (round != _reloadRound) return;
        _tasks = tasks.Where(t => !_hidden.Contains(t.Id)).ToList();

        // De regels worden vervangen; stond het toetsenbord op een taak, dan gaat het daarna weer daarheen.
        if (Keyboard.FocusedElement is CheckBox check && RowOf(check) is { } focused && IsAncestorOf(check))
        {
            var inCompleted = _completedRows.Contains(focused);
            var index = (inCompleted ? _completedRows : _openRows).IndexOf(focused);
            _ = Dispatcher.InvokeAsync(() => FocusTask(inCompleted, focused.Task.Id, index), DispatcherPriority.Loaded);
        }

        var can = _provider.Capabilities;
        _openRows = TaskOrdering.Ordered(_tasks).Select(t => new TaskRow(t, can.Importance, can.Planned)).ToList();
        var completed = _completedRows = TaskOrdering.Completed(_tasks).Select(t => new TaskRow(t, can.Importance, can.Planned)).ToList();

        OpenList.ItemsSource = _openRows;
        CompletedList.ItemsSource = completed;
        EmptyHint.Visibility = _openRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CompletedExpander.Header = Loc.F("Voltooid ({0})", completed.Count);
        CompletedExpander.Visibility = completed.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>De verversknop: nu meteen kijken of er op een ander apparaat iets is veranderd.</summary>
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_provider is not IRefreshableTaskProvider refreshable) return;
        RefreshButton.IsEnabled = false;
        try
        {
            await refreshable.RefreshAsync();
        }
        catch (Exception ex) when (TaskErrors.IsHandled(ex))
        {
            ShowStatus(TaskErrors.Message(ex));
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
        await ReloadAsync();
    }

    private static TaskRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as TaskRow;

    /// <summary>
    /// Voert een wijziging uit en toont een fout van de bron als melding. Nodig omdat de
    /// gebeurtenis-afhandelaars hieronder <c>async void</c> zijn: een niet-afgevangen fout daar sluit de app af.
    /// Bij een fout wordt de lijst opnieuw opgehaald, zodat het scherm weer klopt met de bron.
    /// </summary>
    /// <returns><c>false</c> als de wijziging mislukte.</returns>
    private async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (Exception ex) when (TaskErrors.IsHandled(ex))
        {
            // Eerst de lijst herladen (die meldt bij succes "alles goed" en wist de melding),
            // dan pas de foutmelding tonen, anders ziet de gebruiker hem nooit.
            await ReloadAsync();
            ShowStatus(TaskErrors.Message(ex));
            return false;
        }
    }

    private Task SaveAsync(TaskItem task) => TryAsync(() => _provider.UpdateAsync([task]));

    // ---------- Toevoegen ----------

    private async void NewTaskBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            NewTaskBox.Clear();
            return;
        }
        if (e.Key != Key.Enter) return;

        var title = NewTaskBox.Text.Trim();
        if (title.Length == 0) return;
        NewTaskBox.Clear();
        // Weigert de bron de taak (te lang, token geweigerd), dan staat wat je typte er weer; offline gaat hij in de wachtrij.
        if (!await TryAsync(() => _provider.AddAsync(_listId, new TaskItem { Title = title, SortOrder = TaskOrdering.TopOrder(_tasks) }))
            && NewTaskBox.Text.Length == 0)
        {
            NewTaskBox.Text = title;
            NewTaskBox.CaretIndex = title.Length;
        }
    }

    // ---------- Afvinken, belangrijk, deadline ----------

    private async void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var task = row.Task;
        task.IsCompleted = !task.IsCompleted;
        task.CompletedAt = task.IsCompleted ? DateTimeOffset.UtcNow : null;
        if (!task.IsCompleted) task.SortOrder = TaskOrdering.TopOrder(_tasks.Where(t => t.Id != task.Id));
        await SaveAsync(task);
    }

    private async void ToggleImportant_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        row.Task.Importance = row.IsImportant ? TaskImportance.Normal : TaskImportance.High;
        await SaveAsync(row.Task);
    }

    private async void Due_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row || sender is not MenuItem { Tag: string choice }) return;
        row.Task.DueDate = DateOf(choice);
        await SaveAsync(row.Task);
    }

    private async void Planned_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row || sender is not MenuItem { Tag: string choice }) return;
        row.Task.PlannedDate = DateOf(choice);
        await SaveAsync(row.Task);
    }

    private static DateOnly? DateOf(string choice)
    {
        var today = DueDates.Today;
        return choice switch
        {
            "today" => today,
            "tomorrow" => today.AddDays(1),
            "nextweek" => DueDates.NextWeek(today),
            _ => null,
        };
    }

    private async void Calendar_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PickedDate(sender) is not var (row, date)) return;
        row.Task.DueDate = date;
        await SaveAsync(row.Task);
    }

    private async void PlannedCalendar_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PickedDate(sender) is not var (row, date)) return;
        row.Task.PlannedDate = date;
        await SaveAsync(row.Task);
    }

    private static (TaskRow Row, DateOnly Date)? PickedDate(object? sender)
    {
        if (sender is not Calendar { SelectedDate: { } date } calendar || RowOf(calendar) is not { } row) return null;

        // De kalender houdt de muis vast; loslaten, anders is de volgende klik "weg".
        Mouse.Capture(null);
        CloseContextMenu(calendar);
        return (row, DateOnly.FromDateTime(date));
    }

    private static void CloseContextMenu(DependencyObject element)
    {
        for (var current = element; current is not null; current = LogicalTreeHelper.GetParent(current))
        {
            if (current is ContextMenu menu)
            {
                menu.IsOpen = false;
                return;
            }
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) await DeleteAsync(row.Task);
    }

    // ---------- Verwijderen en ongedaan maken ----------

    /// <summary>Haalt de taak uit beeld; de bron hoort het pas als "Ongedaan maken" voorbij is.</summary>
    internal async Task DeleteAsync(TaskItem task)
    {
        var previous = CommitDeleteAsync(); // er is één taak tegelijk terug te halen
        _pendingDelete = task;
        _hidden.Add(task.Id);
        _undoTimer.Start();
        UndoText.Text = Loc.F("Verwijderd: {0}", task.Title);
        UndoBar.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(UndoText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        await ReloadAsync();
        await previous;
    }

    private async void Undo_Click(object sender, RoutedEventArgs e) => await UndoDeleteAsync();

    internal async Task UndoDeleteAsync()
    {
        if (TakePendingDelete() is not { } task) return;
        _hidden.Remove(task.Id);
        await ReloadAsync();
        FocusTask(task.IsCompleted, task.Id, 0);
    }

    internal async Task CommitDeleteAsync()
    {
        if (TakePendingDelete() is not { } task) return;
        await TryAsync(async () =>
        {
            try { await _provider.DeleteAsync(_listId, task.Id); }
            finally { _hidden.Remove(task.Id); } // mislukt? dan hoort de taak weer in beeld
        });
    }

    /// <summary>
    /// Bij het afsluiten: verwijdert wat nog wachtte, los van de UI-thread zodat de app daar even op kan wachten.
    /// <c>null</c> als er niets wachtte.
    /// </summary>
    internal Task? CommitDeleteOnExit() =>
        TakePendingDelete() is { } task ? Task.Run(() => _provider.DeleteAsync(_listId, task.Id)) : null;

    private TaskItem? TakePendingDelete()
    {
        var task = _pendingDelete;
        _pendingDelete = null;
        _undoTimer.Stop();
        UndoBar.Visibility = Visibility.Collapsed;
        return task;
    }

    // ---------- Toetsenbord ----------

    /// <summary>
    /// Toetsen op een taak. Spatie (afvinken), de pijltjes (andere taak) en de menutoets doet WPF zelf, omdat het
    /// toetsenbord op het vinkje staat.
    /// </summary>
    private async void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not CheckBox || RowOf(e.OriginalSource) is not { } row) return;
        var alt = Keyboard.Modifiers == ModifierKeys.Alt;
        switch (e.Key == Key.System ? e.SystemKey : e.Key)
        {
            case Key.Delete:
                e.Handled = true;
                await DeleteAsync(row.Task);
                break;
            case Key.F2 or Key.Enter:
                e.Handled = true;
                row.IsEditing = true;
                break;
            case Key.Up when alt:
                e.Handled = true;
                await MoveByKeyAsync(row, up: true);
                break;
            case Key.Down when alt:
                e.Handled = true;
                await MoveByKeyAsync(row, up: false);
                break;
        }
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _pendingDelete is null || e.Key != Key.Z || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        await UndoDeleteAsync();
    }

    /// <summary>Eén plek omhoog of omlaag, langs de buur van hetzelfde niveau (een subtaak blijft onder zijn hoofdtaak).</summary>
    internal async Task MoveByKeyAsync(TaskRow row, bool up)
    {
        if (!_provider.Capabilities.Reorder || row.IsCompleted) return;
        var siblings = _openRows.Where(r => r.Task.ParentId == row.Task.ParentId).ToList();
        var neighbor = siblings.ElementAtOrDefault(siblings.IndexOf(row) + (up ? -1 : 1));
        if (neighbor is null) return;
        var index = _openRows.IndexOf(neighbor) + (up ? 0 : 1);
        await TryAsync(() => _provider.MoveAsync(_listId, row.Task.Id, index));
    }

    /// <summary>Zet het toetsenbord op deze taak; is hij weg, dan op wat er nu op zijn plek staat.</summary>
    private void FocusTask(bool completed, string taskId, int index)
    {
        var (list, rows) = completed ? (CompletedList, _completedRows) : (OpenList, _openRows);
        var found = rows.FindIndex(r => r.Task.Id == taskId);
        if (found < 0) found = Math.Min(index, rows.Count - 1);
        list.UpdateLayout(); // de regels zijn net vervangen en bestaan anders nog niet
        if (found >= 0 && list.ItemContainerGenerator.ContainerFromIndex(found) is ContentPresenter { ContentTemplate: { } template } presenter
            && template.FindName("Check", presenter) is CheckBox check)
            check.Focus();
        else
            NewTaskBox.Focus();
    }

    // ---------- Wijzigen (de tekst van de taak) ----------

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) row.IsEditing = true;
    }

    private void Editor_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox { IsVisible: true } editor || RowOf(editor) is not { } row) return;
        editor.Text = row.Title;
        Window.GetWindow(editor)?.Activate();
        editor.Focus();
        editor.SelectAll();
    }

    private async void Editor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || RowOf(sender) is not { } row) return;
        e.Handled = true;
        var saving = EndEditAsync(sender, commit: e.Key == Key.Enter);
        FocusTask(row.IsCompleted, row.Task.Id, 0); // verder met het toetsenbord waar je was
        await saving;
    }

    private async void Editor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        await EndEditAsync(sender, commit: true);

    private async Task EndEditAsync(object sender, bool commit)
    {
        if (sender is not TextBox editor || RowOf(editor) is not { IsEditing: true } row) return;
        row.IsEditing = false;

        var title = editor.Text.Trim();
        if (!commit || title.Length == 0 || title == row.Task.Title) return;
        row.Task.Title = title;
        await SaveAsync(row.Task);
    }

    // ---------- Verslepen ----------

    private void Row_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        if (e.ClickCount == 2 && !IsInsideButton(e.OriginalSource) && RowOf(sender) is { IsEditing: false } row)
        {
            row.IsEditing = true;
            e.Handled = true;
        }
    }

    private void Row_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || IsInsideButton(e.OriginalSource)) return;
        if (!_provider.Capabilities.Reorder) return; // deze bron kent geen volgorde: DonkiePane sorteert zelf
        if (RowOf(sender) is not { IsEditing: false, IsCompleted: false } row) return;

        var delta = e.GetPosition(this) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(TaskDataFormat, row.Task.Id), DragDropEffects.Move);
    }

    private void OpenList_DragOver(object sender, DragEventArgs e)
    {
        var ok = e.Data.GetData(TaskDataFormat) is string id && _openRows.Any(r => r.Task.Id == id);
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OpenList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TaskDataFormat) is not string id) return;
        e.Handled = true;

        var index = DropIndex(e);
        await TryAsync(() => _provider.MoveAsync(_listId, id, index));
    }

    /// <summary>De taak onder de muis bepaalt de plek: de gesleepte taak komt ervóór (of erna, op de onderste helft).</summary>
    private int DropIndex(DragEventArgs e)
    {
        var hit = OpenList.InputHitTest(e.GetPosition(OpenList)) as DependencyObject;
        while (hit is not null and not ContentPresenter)
            hit = VisualTreeHelper.GetParent(hit);
        if (hit is not ContentPresenter { Content: TaskRow target } presenter) return -1;

        var index = _openRows.IndexOf(target);
        var lowerHalf = e.GetPosition(presenter).Y > presenter.ActualHeight / 2;
        return lowerHalf ? index + 1 : index;
    }

    private static bool IsInsideButton(object source)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is ButtonBase) return true;
        return false;
    }
}
