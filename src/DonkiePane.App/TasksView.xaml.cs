using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
    private int _reloadRound; // alleen op de UI-thread

    public TasksView(ITaskProvider provider, string listId)
    {
        InitializeComponent();
        _provider = provider;
        _listId = listId;
        RefreshButton.Visibility = provider is IRefreshableTaskProvider ? Visibility.Visible : Visibility.Collapsed;

        Loaded += async (_, _) =>
        {
            _provider.ListChanged += Provider_ListChanged;
            _provider.StatusChanged += Provider_StatusChanged;
            await ReloadAsync();
        };
        Unloaded += (_, _) =>
        {
            _provider.ListChanged -= Provider_ListChanged;
            _provider.StatusChanged -= Provider_StatusChanged;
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
        _tasks = tasks;

        var showStar = _provider.Capabilities.Importance;
        _openRows = TaskOrdering.Ordered(_tasks).Select(t => new TaskRow(t, showStar)).ToList();
        var completed = TaskOrdering.Completed(_tasks).Select(t => new TaskRow(t, showStar)).ToList();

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
        var today = DueDates.Today;
        row.Task.DueDate = choice switch
        {
            "today" => today,
            "tomorrow" => today.AddDays(1),
            "nextweek" => DueDates.NextWeek(today),
            _ => null,
        };
        await SaveAsync(row.Task);
    }

    private async void Calendar_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not Calendar { SelectedDate: { } date } calendar || RowOf(calendar) is not { } row) return;

        // De kalender houdt de muis vast; loslaten, anders is de volgende klik "weg".
        Mouse.Capture(null);
        CloseContextMenu(calendar);

        row.Task.DueDate = DateOnly.FromDateTime(date);
        await SaveAsync(row.Task);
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
        if (RowOf(sender) is { } row) await TryAsync(() => _provider.DeleteAsync(_listId, row.Task.Id));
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
        if (e.Key == Key.Enter) await EndEditAsync(sender, commit: true);
        else if (e.Key == Key.Escape) await EndEditAsync(sender, commit: false);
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
