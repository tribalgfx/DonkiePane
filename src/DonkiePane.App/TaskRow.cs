using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using DonkiePane.Tasks;

namespace DonkiePane.App;

/// <summary>Eén taak zoals een taakpane hem toont.</summary>
/// <param name="showStar">Of de bron "belangrijk" kent; Google Taken niet, dan is er geen ster.</param>
/// <param name="showPlanned">Of de bron een geplande dag kent (Google Taken).</param>
public sealed class TaskRow(TaskItem task, bool showStar = true, bool showPlanned = false) : INotifyPropertyChanged
{
    private bool _isEditing;

    public TaskItem Task { get; } = task;

    public string Title => Task.Title;
    public bool IsCompleted => Task.IsCompleted;
    public bool IsImportant => Task.Importance == TaskImportance.High;
    public bool ShowStar { get; } = showStar;
    public bool ShowPlanned { get; } = showPlanned;

    /// <summary>Een subtaak springt in onder zijn hoofdtaak.</summary>
    public System.Windows.Thickness RowMargin => new(Task.ParentId is null ? 0 : 22, 1, 0, 1);
    public bool HasDueDate => DueText.Length > 0;

    /// <summary>De deadline, met daarachter de geplande dag als de bron die kent.</summary>
    public string DueText => string.Join(" · ", new[]
    {
        Task.DueDate is { } due ? DueDates.Format(due, DueDates.Today, Loc.Culture) : "",
        Task.PlannedDate is { } planned ? Loc.F("Gepland: {0}", DueDates.Format(planned, DueDates.Today, Loc.Culture)) : "",
    }.Where(t => t.Length > 0));

    /// <summary>Wat een schermlezer bij het vinkje voorleest.</summary>
    public string SpokenText => string.Join(", ", new[] { Title, DueText, IsImportant ? Loc.T("Belangrijk") : "" }.Where(t => t.Length > 0));

    /// <summary>De deadline is voorbij; zonder deadline telt de geplande dag.</summary>
    public bool IsOverdue => !Task.IsCompleted && (Task.DueDate ?? Task.PlannedDate) is { } due && DueDates.IsOverdue(due, DueDates.Today);

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (_isEditing == value) return;
            _isEditing = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
