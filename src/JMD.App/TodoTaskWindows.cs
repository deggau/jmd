using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using JMD.Core;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MessageBox = System.Windows.MessageBox;
using ComboBox = System.Windows.Controls.ComboBox;

namespace JMD.App;

internal sealed class TodoTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? SkippedAt { get; set; }
    public int TaskNumber { get; set; }
    public int? ReminderIntervalMinutes { get; set; }
    public DateTimeOffset? ScheduledReminderAt { get; set; }
    public bool IsCriticalReminder { get; set; }
    public DateTimeOffset? ScheduledReminderSentAt { get; set; }
    public List<string> LinkedTaskIds { get; set; } = [];
    public string CategoryColor { get; set; } = "Verde";
    public DateTimeOffset? LastReminderAt { get; set; }
    public string Urls { get; set; } = "";
    public string Attachments { get; set; } = "";
    public DateTimeOffset? PausedAt { get; set; }
    public string PauseReason { get; set; } = "";
    public string PausedBy { get; set; } = "";
    public string SolutionDescription { get; set; } = "";
    public List<TodoTaskChecklistEntry> Checklist { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public bool IsRecurring { get; set; }
    public int RecurrenceInterval { get; set; } = 1;
    public string RecurrenceUnit { get; set; } = "day";
    public List<DayOfWeek> RecurrenceWeekdays { get; set; } = [];
    public DateTimeOffset? RecurrenceEndDate { get; set; }
    public string? RecurringReminderTime { get; set; }
    public List<DayOfWeek> RecurringReminderWeekdays { get; set; } = [];
    public string? RecurrenceSeriesId { get; set; }
}

internal static class TodoTaskTagPalette
{
    private static readonly Color[] Colors =
    [
        Color.FromRgb(112, 190, 255), Color.FromRgb(255, 159, 122), Color.FromRgb(194, 154, 255),
        Color.FromRgb(117, 220, 168), Color.FromRgb(255, 211, 105), Color.FromRgb(255, 126, 171)
    ];

    public static Color ColorFor(string tag)
    {
        uint hash = 2166136261;
        foreach (var character in tag.ToUpperInvariant()) hash = (hash ^ character) * 16777619;
        return Colors[(int)(hash % (uint)Colors.Length)];
    }
}

internal sealed class TodoTaskReportWindow : Window
{
    private const string AllComputersFilter = "__all__";
    private IReadOnlyList<TodoTaskReportComputer> _computers;
    private readonly Grid _calendar = new() { Width = 300, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly WrapPanel _calendarLegend = new() { Width = 300, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 0, 0) };
    private readonly StackPanel _report = new();
    private readonly TextBlock _rangeLabel = new();
    private readonly Button _showMonthButton;
    private readonly Button _calendarToggleButton;
    private readonly System.Windows.Controls.CheckBox _executedOnly = new() { Content = "Executado", VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _computerFilter = new() { Width = 220, Height = 34, Margin = new Thickness(0, 10, 0, 0) };
    private string _selectedComputerId = "__local__";
    private bool _calendarExpanded = true;
    private DateTime _displayMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private TodoTaskDateFilter _dateFilter = new();

    public TodoTaskReportWindow(IReadOnlyList<TodoTaskReportComputer> computers)
    {
        _computers = computers;
        Title = "Relatório de tarefas"; Width = Math.Min(1100, SystemParameters.WorkArea.Width - 80);
        Height = Math.Min(820, SystemParameters.WorkArea.Height - 80); MinWidth = 680; MinHeight = 480;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize; ShowInTaskbar = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)); WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new DockPanel { Margin = new Thickness(24) };
        var header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleBar = new Border { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center };
        titleBar.Child = new TextBlock { Text = "Relatório de tarefas", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        header.Children.Add(titleBar);
        var close = ReportButton("×"); close.Width = 36; close.Height = 36; close.FontSize = 20; close.ToolTip = "Fechar relatório";
        close.Click += (_, _) => Close(); Grid.SetColumn(close, 1); header.Children.Add(close);
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        var calendarPanel = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        calendarPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        calendarPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _executedOnly.Style = (Style)System.Windows.Application.Current.FindResource("CompactToggleCheckBoxStyle");
        _executedOnly.HorizontalAlignment = HorizontalAlignment.Left;
        _executedOnly.Margin = new Thickness(0, 4, 12, 0);
        _executedOnly.ToolTip = "Mostrar somente tarefas e etapas concluídas";
        _executedOnly.Checked += (_, _) => RefreshReport();
        _executedOnly.Unchecked += (_, _) => RefreshReport();
        var filters = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        filters.Children.Add(_executedOnly);
        _computerFilter.Style = (Style)System.Windows.Application.Current.FindResource("JeyModelComboBoxStyle");
        _computerFilter.ToolTip = "Filtrar relatório e calendário por computador";
        _computerFilter.SelectionChanged += (_, _) =>
        {
            if (_computerFilter.SelectedItem is ComboBoxItem option && option.Tag is string id)
            {
                _selectedComputerId = id;
                RefreshReport();
            }
        };
        filters.Children.Add(_computerFilter);
        Grid.SetColumn(filters, 0);
        calendarPanel.Children.Add(filters);
        var calendarControlsPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var calendarControls = new DockPanel { Width = 340, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 8) };
        var nextMonth = ReportButton("›"); nextMonth.ToolTip = "Próximo mês";
        nextMonth.Click += (_, _) => { _displayMonth = _displayMonth.AddMonths(1); _dateFilter = new(); RefreshReport(); };
        DockPanel.SetDock(nextMonth, Dock.Right); calendarControls.Children.Add(nextMonth);
        _calendarToggleButton = ReportButton("⌄"); _calendarToggleButton.ToolTip = "Recolher calendário";
        _calendarToggleButton.Click += (_, _) =>
        {
            _calendarExpanded = !_calendarExpanded;
            _calendar.Visibility = _calendarExpanded ? Visibility.Visible : Visibility.Collapsed;
            _calendarLegend.Visibility = _calendarExpanded ? Visibility.Visible : Visibility.Collapsed;
            _calendarToggleButton.Content = _calendarExpanded ? "⌄" : "▦";
            _calendarToggleButton.ToolTip = _calendarExpanded ? "Recolher calendário" : "Expandir calendário";
        };
        DockPanel.SetDock(_calendarToggleButton, Dock.Right); calendarControls.Children.Add(_calendarToggleButton);
        var previousMonth = ReportButton("‹"); previousMonth.ToolTip = "Mês anterior";
        previousMonth.Click += (_, _) => { _displayMonth = _displayMonth.AddMonths(-1); _dateFilter = new(); RefreshReport(); };
        DockPanel.SetDock(previousMonth, Dock.Left); calendarControls.Children.Add(previousMonth);
        var monthControls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _rangeLabel.Foreground = new SolidColorBrush(Color.FromRgb(220, 223, 230));
        _rangeLabel.VerticalAlignment = VerticalAlignment.Center; _rangeLabel.FontSize = 14; _rangeLabel.FontWeight = FontWeights.SemiBold;
        monthControls.Children.Add(_rangeLabel);
        _showMonthButton = ReportButton("Mês"); _showMonthButton.Margin = new Thickness(10, 0, 0, 0); _showMonthButton.ToolTip = "Mostrar todas as atividades do mês";
        _showMonthButton.Click += (_, _) => { _dateFilter = new(); RefreshReport(); };
        monthControls.Children.Add(_showMonthButton); DockPanel.SetDock(monthControls, Dock.Left); calendarControls.Children.Add(monthControls);
        calendarControlsPanel.Children.Add(calendarControls);
        calendarControlsPanel.Children.Add(_calendar);
        calendarControlsPanel.Children.Add(_calendarLegend);
        Grid.SetColumn(calendarControlsPanel, 1);
        calendarPanel.Children.Add(calendarControlsPanel);
        DockPanel.SetDock(calendarPanel, Dock.Top); root.Children.Add(calendarPanel);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _report });
        Content = root;
        UpdateComputers(_computers);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        RefreshReport();
    }

    private void RefreshReport()
    {
        var (startDate, endDate) = TodoTaskDateFilterPolicy.Resolve(_dateFilter, _displayMonth);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        _rangeLabel.Text = _dateFilter.StartDate is { } start
            ? _dateFilter.EndDate is { } end && end.Date != start.Date
                ? $"{start:dd/MM/yyyy} – {end:dd/MM/yyyy}"
                : start.ToString("dd 'de' MMMM yyyy", culture)
            : culture.TextInfo.ToTitleCase(_displayMonth.ToString("MMMM yyyy", culture));
        _showMonthButton.Visibility = _dateFilter.HasSelection ? Visibility.Visible : Visibility.Collapsed;
        var selectedComputers = _selectedComputerId == AllComputersFilter
            ? _computers
            : _computers.Where(computer => computer.Id == _selectedComputerId).ToList();
        var visible = selectedComputers.SelectMany(computer => computer.Events
            .Select(entry => (Entry: entry, LocalTime: entry.OccurredAt.ToLocalTime(), Computer: computer)))
            .Where(item => item.LocalTime.Date >= startDate && item.LocalTime.Date <= endDate)
            .Where(item => !_executedOnly.IsChecked.GetValueOrDefault() || IsCompletionEvent(item.Entry)).ToList();
        RenderCalendar(selectedComputers);

        _report.Children.Clear();
        foreach (var dayGroup in visible.GroupBy(item => item.LocalTime.Date).OrderByDescending(group => group.Key))
        {
            _report.Children.Add(new TextBlock { Text = dayGroup.Key.ToString("dddd, dd 'de' MMMM 'de' yyyy", culture), Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 8) });
            var periods = new[] { "Manhã", "Tarde", "Noite" };
            var columns = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var _ in periods) columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var periodIndex = 0; periodIndex < periods.Length; periodIndex++)
            {
                var periodName = periods[periodIndex];
                var periodPanel = new StackPanel { Margin = new Thickness(periodIndex == 0 ? 0 : 5, 0, periodIndex == periods.Length - 1 ? 0 : 5, 0) };
                periodPanel.Children.Add(new TextBlock { Text = periodName, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) });
                var periodEvents = dayGroup.Where(item =>
                {
                    var hour = item.LocalTime.Hour;
                    var itemPeriod = hour >= 5 && hour < 12 ? "Manhã" : hour >= 12 && hour < 18 ? "Tarde" : "Noite";
                    return itemPeriod == periodName;
                }).OrderByDescending(item => item.LocalTime).ToList();
                if (_executedOnly.IsChecked == true)
                {
                    var taskGroups = periodEvents.GroupBy(item => item.Computer.Id + ":" + GetExecutedTaskGrouping(item.Entry), StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(group => group.Max(item => item.LocalTime));
                    foreach (var taskGroup in taskGroups)
                    {
                        var orderedActions = taskGroup.OrderBy(item => item.LocalTime).ToList();
                        var latest = orderedActions[^1];
                        var card = new Border { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 5) };
                        var content = new StackPanel();
                        content.Children.Add(ComputerBadge(latest.Computer, latest.Entry));
                        content.Children.Add(new TextBlock { Text = GetExecutedTaskLabel(latest.Entry), Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                        foreach (var action in orderedActions)
                        {
                            var actionText = GetExecutedActionLabel(action.Entry);
                            content.Children.Add(new TextBlock
                            {
                                Text = $"{action.LocalTime:HH:mm}  ·  {actionText}",
                                Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)),
                                FontSize = 11,
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 5, 0, 0)
                            });
                        }
                        card.Child = content;
                        periodPanel.Children.Add(card);
                    }
                }
                else
                {
                    foreach (var item in periodEvents)
                    {
                        var card = new Border { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 5) };
                        var content = new StackPanel();
                        content.Children.Add(ComputerBadge(item.Computer, item.Entry));
                        content.Children.Add(new TextBlock { Text = $"{item.LocalTime:HH:mm}  ·  {item.Entry.CommandName}", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                        if (!string.IsNullOrWhiteSpace(item.Entry.AfterValue))
                            content.Children.Add(new TextBlock { Text = item.Entry.AfterValue, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
                        card.Child = content; periodPanel.Children.Add(card);
                    }
                }
                if (periodEvents.Count == 0)
                    periodPanel.Children.Add(new TextBlock { Text = "—", Foreground = new SolidColorBrush(Color.FromRgb(100, 104, 114)), FontSize = 12, Margin = new Thickness(2, 5, 0, 0) });
                Grid.SetColumn(periodPanel, periodIndex); columns.Children.Add(periodPanel);
            }
            _report.Children.Add(columns);
        }
        if (visible.Count == 0) _report.Children.Add(new TextBlock { Text = "Nenhuma atividade de tarefa neste período.", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 13, Margin = new Thickness(0, 16, 0, 0) });
    }

    public void UpdateComputers(IReadOnlyList<TodoTaskReportComputer> computers)
    {
        var localComputer = computers.FirstOrDefault(computer => computer.Id == "__local__")
            ?? new TodoTaskReportComputer("__local__", Environment.MachineName, TodoTaskComputerPalette.Local, []);
        _computers = [localComputer, .. computers.Where(computer => computer.Id != "__local__")];
        var selected = _selectedComputerId;
        _computerFilter.Items.Clear();
        foreach (var computer in _computers) _computerFilter.Items.Add(CreateComputerFilterItem(computer));
        if (_computers.Count > 1)
            _computerFilter.Items.Add(new ComboBoxItem { Content = "Todos os computadores", Tag = AllComputersFilter });

        var selectedOption = _computerFilter.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(option => string.Equals(option.Tag as string, selected, StringComparison.Ordinal));
        _computerFilter.SelectedItem = selectedOption ?? _computerFilter.Items[0];
        _selectedComputerId = (_computerFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "__local__";
        RefreshReport();
    }

    private static bool IsCompletionEvent(ConversionHistoryEntry entry)
    {
        if (entry.CommandName.StartsWith("Tarefa concluída", StringComparison.OrdinalIgnoreCase)) return true;
        if (!entry.CommandName.StartsWith("Tarefa checklist", StringComparison.OrdinalIgnoreCase)) return false;
        return entry.AfterValue.Contains("concluído", StringComparison.OrdinalIgnoreCase)
            || entry.AfterValue.Contains("concluída", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetExecutedTaskGrouping(ConversionHistoryEntry entry)
    {
        var label = GetExecutedTaskLabel(entry);
        var closingParenthesis = label.IndexOf(')');
        if (label.StartsWith('(') && closingParenthesis > 0)
            return $"reference:{label[..(closingParenthesis + 1)]}";
        return $"title:{label.Trim()}";
    }

    private static string GetExecutedTaskLabel(ConversionHistoryEntry entry)
    {
        var separator = entry.CommandName.IndexOf(" — ", StringComparison.Ordinal);
        if (separator >= 0 && separator + 3 < entry.CommandName.Length)
            return entry.CommandName[(separator + 3)..].Trim();
        return entry.AfterValue.Trim();
    }

    private static string GetExecutedActionLabel(ConversionHistoryEntry entry)
    {
        if (!entry.CommandName.StartsWith("Tarefa checklist", StringComparison.OrdinalIgnoreCase))
            if (entry.AfterValue.Contains("Solução:", StringComparison.CurrentCultureIgnoreCase)) return entry.AfterValue.Trim();
        if (!entry.CommandName.StartsWith("Tarefa checklist", StringComparison.OrdinalIgnoreCase))
            return "Tarefa concluída";
        return string.IsNullOrWhiteSpace(entry.AfterValue) ? "Etapa concluída" : entry.AfterValue.Trim();
    }

    private void RenderCalendar(IReadOnlyList<TodoTaskReportComputer> computers)
    {
        _calendar.Children.Clear();
        _calendar.RowDefinitions.Clear();
        _calendar.ColumnDefinitions.Clear();
        for (var column = 0; column < 7; column++)
            _calendar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _calendar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var weekdays = new[] { "Dom", "Seg", "Ter", "Qua", "Qui", "Sex", "Sáb" };
        for (var column = 0; column < weekdays.Length; column++)
        {
            var label = new TextBlock { Text = weekdays[column], Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 5) };
            Grid.SetColumn(label, column); _calendar.Children.Add(label);
        }

        var dayComputers = computers.SelectMany(computer => computer.Events
                .Select(entry => (Date: entry.OccurredAt.ToLocalTime().Date, Computer: computer)))
            .Where(item => item.Date.Year == _displayMonth.Year && item.Date.Month == _displayMonth.Month)
            .GroupBy(item => item.Date)
            .ToDictionary(group => group.Key, group => group.GroupBy(item => item.Computer.Id)
                .Select(computerGroup => (Computer: computerGroup.First().Computer, Count: computerGroup.Count())).ToList());
        _calendarLegend.Children.Clear();
        foreach (var computer in dayComputers.Values.SelectMany(day => day).Select(item => item.Computer).DistinctBy(computer => computer.Id))
            _calendarLegend.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 0, 5, 5),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(computer.Color), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = computer.Name, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), FontSize = 9, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            });
        var firstDayOffset = TodoTaskDateFilterPolicy.GetWeekdayColumn(_displayMonth.DayOfWeek);
        var daysInMonth = DateTime.DaysInMonth(_displayMonth.Year, _displayMonth.Month);
        var weekRows = (firstDayOffset + daysInMonth + 6) / 7;
        for (var row = 0; row < weekRows; row++) _calendar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });

        for (var dayNumber = 1; dayNumber <= daysInMonth; dayNumber++)
        {
            var index = firstDayOffset + dayNumber - 1;
            var row = index / 7 + 1;
            var column = index % 7;
            var date = new DateTime(_displayMonth.Year, _displayMonth.Month, dayNumber);
            var hasEvents = dayComputers.TryGetValue(date, out var computersForDay);
            var inSelectedRange = TodoTaskDateFilterPolicy.Contains(_dateFilter, date);
            var selectedEndpoint = _dateFilter.StartDate?.Date == date || _dateFilter.EndDate?.Date == date;
            var dayButton = new Button
            {
                Content = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = dayNumber.ToString(System.Globalization.CultureInfo.CurrentCulture), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 },
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(0, 2, 0, 0),
                            Children = { }
                        }
                    }
                },
                Margin = new Thickness(2), Padding = new Thickness(2), BorderThickness = selectedEndpoint ? new Thickness(1) : new Thickness(0),
                BorderBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
                Background = inSelectedRange ? new SolidColorBrush(Color.FromRgb(61, 77, 53)) : new SolidColorBrush(Color.FromRgb(34, 37, 45)),
                Foreground = Brushes.White, Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hasEvents
                    ? $"{date:dd/MM/yyyy}\n{string.Join("\n", computersForDay!.Select(item => $"{item.Computer.Name}: {item.Count} {(item.Count == 1 ? "evento" : "eventos")}"))}\nClique para filtrar; Shift+clique para selecionar o fim do intervalo"
                    : $"{date:dd/MM/yyyy} · sem eventos\nClique para filtrar; Shift+clique para selecionar o fim do intervalo"
            };
            var computerDots = (StackPanel)((StackPanel)dayButton.Content).Children[1];
            if (hasEvents)
                foreach (var item in computersForDay!)
                    computerDots.Children.Add(new System.Windows.Shapes.Ellipse
                    {
                        Width = 5, Height = 5, Margin = new Thickness(1, 0, 1, 0),
                        Fill = new SolidColorBrush(item.Computer.Color), ToolTip = item.Computer.Name
                    });
            dayButton.Click += (_, _) =>
            {
                _dateFilter = TodoTaskDateFilterPolicy.SelectDay(_dateFilter, date, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                RefreshReport();
            };
            Grid.SetRow(dayButton, row); Grid.SetColumn(dayButton, column); _calendar.Children.Add(dayButton);
        }
    }

    private static ComboBoxItem CreateComputerFilterItem(TodoTaskReportComputer computer)
        => new()
        {
            Tag = computer.Id,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(computer.Color), Margin = new Thickness(0, 0, 8, 0) },
                    new TextBlock { Text = computer.Name, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };

    private static WrapPanel ComputerBadge(TodoTaskReportComputer computer, ConversionHistoryEntry entry)
    {
        var badges = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 5) };
        badges.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(38, computer.Color.R, computer.Color.G, computer.Color.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(110, computer.Color.R, computer.Color.G, computer.Color.B)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 5, 3),
            Child = new TextBlock { Text = computer.Name, Foreground = new SolidColorBrush(computer.Color), FontSize = 9, VerticalAlignment = VerticalAlignment.Center }
        });
        foreach (var tag in GetTaskTags(computer, entry))
            badges.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(46, TodoTaskTagPalette.ColorFor(tag).R, TodoTaskTagPalette.ColorFor(tag).G, TodoTaskTagPalette.ColorFor(tag).B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, TodoTaskTagPalette.ColorFor(tag).R, TodoTaskTagPalette.ColorFor(tag).G, TodoTaskTagPalette.ColorFor(tag).B)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(5, 0, 5, 0),
                Margin = new Thickness(0, 0, 5, 3),
                Child = new TextBlock { Text = tag, Foreground = new SolidColorBrush(TodoTaskTagPalette.ColorFor(tag)), FontSize = 8, VerticalAlignment = VerticalAlignment.Center }
            });
        return badges;
    }

    private static IReadOnlyList<string> GetTaskTags(TodoTaskReportComputer computer, ConversionHistoryEntry entry)
    {
        if (computer.Tasks is not { Count: > 0 }) return [];
        var candidates = new List<string>();
        var commandSeparator = entry.CommandName.IndexOf(" — ", StringComparison.Ordinal);
        if (commandSeparator >= 0) candidates.Add(entry.CommandName[(commandSeparator + 3)..].Trim());
        var colonSeparator = entry.CommandName.IndexOf(": ", StringComparison.Ordinal);
        if (colonSeparator >= 0) candidates.Add(entry.CommandName[(colonSeparator + 2)..].Trim());
        var afterSeparator = entry.AfterValue.IndexOf(": ", StringComparison.Ordinal);
        if (afterSeparator >= 0) candidates.Add(entry.AfterValue[(afterSeparator + 2)..].Trim());

        var task = computer.Tasks
            .Where(task => !string.IsNullOrWhiteSpace(task.Title))
            .OrderByDescending(task => task.Title.Length)
            .FirstOrDefault(task => candidates.Any(candidate =>
                string.Equals(candidate, task.Title, StringComparison.CurrentCultureIgnoreCase) ||
                candidate.EndsWith(task.Title, StringComparison.CurrentCultureIgnoreCase) ||
                candidate.StartsWith(task.Title + " — ", StringComparison.CurrentCultureIgnoreCase)));
        return task?.Tags?.Where(tag => !string.IsNullOrWhiteSpace(tag)).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray() ?? [];
    }

    private static Button ReportButton(string text) => new() { Content = text, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(4, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
}

internal sealed record TodoTaskReportComputer(string Id, string Name, Color Color, IReadOnlyList<ConversionHistoryEntry> Events, IReadOnlyList<TodoTaskEntry>? Tasks = null);

internal static class TodoTaskComputerPalette
{
    private static readonly Color[] RemoteColors =
    [
        Color.FromRgb(157, 127, 255), Color.FromRgb(89, 190, 255), Color.FromRgb(255, 174, 92),
        Color.FromRgb(255, 121, 164), Color.FromRgb(88, 214, 173), Color.FromRgb(255, 220, 98)
    ];

    public static Color Local => Color.FromRgb(180, 243, 106);
    public static Color Remote(int index) => RemoteColors[Math.Abs(index) % RemoteColors.Length];
}

internal static class TodoTaskDisplay
{
    public static string Reference(TodoTask task)
    {
        var date = task.CreatedAt.ToLocalTime().Date;
        var relativeDate = date == DateTime.Today ? "Hoje"
            : date == DateTime.Today.AddDays(-1) ? "Ontem"
            : date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.CurrentCulture);
        return $"({relativeDate} - Tarefa {task.TaskNumber})";
    }

    public static string ReminderLabel(TodoTask task)
    {
        var labels = new List<string>();
        if (task.ReminderIntervalMinutes is { } interval)
            labels.Add(task.PausedAt is null ? $"A cada {interval} min" : $"Intervalo suspenso · a cada {interval} min");
        if (task.ScheduledReminderAt is { } scheduled)
        {
            var label = task.PausedAt is not null ? "Suspenso"
                : task.ScheduledReminderSentAt is { } sent && sent >= scheduled ? "Avisado"
                : task.IsCriticalReminder ? "⚠ Lembrete máximo" : "Agendado";
            labels.Add($"{label} em {scheduled.ToLocalTime():dd/MM HH:mm}");
        }
        return string.Join(" · ", labels);
    }
}

internal sealed class TodoTaskEditWindow : Window
{
    private readonly TextBlock _validation = new();
    private readonly TextBlock _appendNotice = new();
    private readonly TextBox _title = new();
    private readonly TextBox _description = new();
    private readonly TextBox _reminderInterval = new();
    private readonly DatePicker _reminderDate = new();
    private readonly TextBox _reminderTime = new();
    private readonly System.Windows.Controls.CheckBox _criticalReminder = new();
    private TextBlock? _reminderDateLabel;
    private readonly StackPanel _recurringReminderWeekdaysPanel = new();
    private readonly List<System.Windows.Controls.CheckBox> _recurringReminderWeekdays = [];
    private readonly TextBox _urls = new();
    private readonly TextBox _attachments = new();
    private readonly WrapPanel _tagOptions = new();
    private readonly Action<string>? _hideTagSuggestion;
    private readonly List<string> _selectedTags = [];
    private readonly List<string> _availableTags = [];
    private readonly IReadOnlyList<TodoTask> _availableTasks;
    private readonly HashSet<string> _linkedTaskIds = new(StringComparer.Ordinal);
    private readonly StackPanel _linkedTasksPanel = new();
    private TextBox? _newTagInput;
    private readonly StackPanel _checklistPanel = new();
    private readonly ComboBox? _destinationPicker;
    private readonly List<(TextBox Title, TextBox Weight, bool Completed)> _checklistRows = [];
    private readonly Button _recurrenceButton = new();
    private readonly StackPanel _recurrenceOptions = new();
    private readonly TextBox _recurrenceInterval = new();
    private readonly ComboBox _recurrenceUnit = new();
    private readonly DatePicker _recurrenceEndDate = new();
    private readonly List<System.Windows.Controls.CheckBox> _recurrenceWeekdays = [];
    private readonly Dictionary<string, Button> _categoryButtons = new(StringComparer.Ordinal);
    private readonly List<UIElement> _tabOrderTail = [];
    private string _categoryColor = "Verde";
    public string TaskTitle => _title.Text.Trim();
    public string Description => _description.Text.Trim();
    public int? ReminderIntervalMinutes => int.TryParse(_reminderInterval.Text.Trim(), out var interval) ? interval : null;
    public DateTimeOffset? ScheduledReminderAt
    {
        get
        {
            if (IsRecurring || _reminderDate.SelectedDate is not { } date ||
                !TimeSpan.TryParseExact(_reminderTime.Text.Trim(), ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var time) ||
                time < TimeSpan.Zero || time >= TimeSpan.FromDays(1)) return null;
            return new DateTimeOffset(DateTime.SpecifyKind(date.Date.Add(time), DateTimeKind.Local));
        }
    }
    public bool IsCriticalReminder => _criticalReminder.IsChecked == true;
    public bool IsRecurring => _recurrenceButton.Tag as bool? == true;
    public string? RecurringReminderTime => IsRecurring && TimeSpan.TryParseExact(_reminderTime.Text.Trim(), ["h\\:mm", "hh\\:mm"], System.Globalization.CultureInfo.InvariantCulture, out var time) && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1)
        ? time.ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture) : null;
    public IReadOnlyList<DayOfWeek> RecurringReminderWeekdays => _recurringReminderWeekdays.Where(check => check.IsChecked == true).Select(check => (DayOfWeek)check.Tag!).ToArray();
    public int RecurrenceInterval => int.TryParse(_recurrenceInterval.Text, out var interval) ? interval : 1;
    public string RecurrenceUnit => (_recurrenceUnit.SelectedItem as ComboBoxItem)?.Tag as string ?? "day";
    public IReadOnlyList<DayOfWeek> RecurrenceWeekdays => _recurrenceWeekdays.Where(check => check.IsChecked == true).Select(check => (DayOfWeek)check.Tag!).ToArray();
    public DateTimeOffset? RecurrenceEndDate => _recurrenceEndDate.SelectedDate is { } date ? new DateTimeOffset(DateTime.SpecifyKind(date.Date, DateTimeKind.Local)) : null;
    public IReadOnlyList<string> LinkedTaskIds => _linkedTaskIds.ToArray();
    private bool HasInvalidReminderTime => !IsRecurring && _reminderDate.SelectedDate is not null && ScheduledReminderAt is null;
    public string CategoryColor => _categoryColor;
    public string Urls => _urls.Text.Trim();
    public string Attachments => _attachments.Text.Trim();
    public IReadOnlyList<string> Tags => _selectedTags.ToArray();
    public IReadOnlyList<TodoTaskChecklistEntry> Checklist => _checklistRows
        .Where(row => !string.IsNullOrWhiteSpace(row.Title.Text))
        .Select(row => new TodoTaskChecklistEntry(row.Title.Text.Trim(),
            decimal.TryParse(row.Weight.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var weight) ? weight : -1m,
            row.Completed)).ToList();
    public string? TargetPeerId => (_destinationPicker?.SelectedItem as ComboBoxItem)?.Tag as string;

    public TodoTaskEditWindow(TodoTask? task = null, string initialDescription = "", string initialUrls = "", string initialAttachments = "",
        IReadOnlyList<DesktopPairedPeer>? connectedPeers = null, string? selectedPeerId = null,
        IReadOnlyList<string>? suggestedTags = null, Action<string>? hideTagSuggestion = null,
        IReadOnlyList<TodoTask>? availableTasks = null)
    {
        _hideTagSuggestion = hideTagSuggestion;
        _availableTasks = availableTasks ?? [];
        _linkedTaskIds.UnionWith(task?.LinkedTaskIds ?? []);
        Title = task is null ? "Nova tarefa" : "Editar tarefa";
        Width = 410; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(18) };
        var titleBar = new Border
        {
            Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.SizeAll,
            Margin = new Thickness(0, 0, 0, 14),
            Child = new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }
        };
        titleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
        };
        panel.Children.Add(titleBar);
        var titleLabelRow = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        _recurrenceButton.Content = "\uE895";
        _recurrenceButton.FontFamily = new FontFamily("Segoe MDL2 Assets");
        _recurrenceButton.Width = 31; _recurrenceButton.Height = 27; _recurrenceButton.Padding = new Thickness(0);
        _recurrenceButton.Background = new SolidColorBrush(Color.FromRgb(8, 10, 14));
        _recurrenceButton.BorderBrush = new SolidColorBrush(Color.FromRgb(45, 49, 59));
        _recurrenceButton.Foreground = new SolidColorBrush(Color.FromRgb(137, 207, 255));
        _recurrenceButton.ToolTip = "Tarefa recorrente";
        System.Windows.Automation.AutomationProperties.SetName(_recurrenceButton, "Tarefa recorrente");
        _recurrenceButton.Tag = task?.IsRecurring == true;
        _recurrenceButton.Click += (_, _) =>
        {
            _recurrenceButton.Tag = !IsRecurring;
            _recurrenceOptions.Visibility = IsRecurring ? Visibility.Visible : Visibility.Collapsed;
            _recurrenceButton.BorderBrush = new SolidColorBrush(IsRecurring ? Color.FromRgb(137, 207, 255) : Color.FromRgb(45, 49, 59));
            _recurrenceButton.Background = new SolidColorBrush(IsRecurring ? Color.FromRgb(22, 33, 43) : Color.FromRgb(8, 10, 14));
            _criticalReminder.Content = IsRecurring
                ? "Notificação máxima no horário escolhido: som e popup até dispensar"
                : "Notificação máxima: som e popup até dispensar";
            UpdateReminderScheduleMode();
        };
        DockPanel.SetDock(_recurrenceButton, Dock.Right); titleLabelRow.Children.Add(_recurrenceButton);
        titleLabelRow.Children.Add(Label("Título")); panel.Children.Add(titleLabelRow);
        StyleBox(_title); _title.Text = task?.Title ?? ""; _title.Margin = new Thickness(0, 4, 0, 8); panel.Children.Add(_title);
        _recurrenceOptions.Margin = new Thickness(0, 0, 0, 10);
        _recurrenceOptions.Visibility = task?.IsRecurring == true ? Visibility.Visible : Visibility.Collapsed;
        _recurrenceOptions.Children.Add(Label("Recorrência"));
        var recurrenceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 5) };
        recurrenceRow.Children.Add(new TextBlock { Text = "A cada", Foreground = new SolidColorBrush(Color.FromRgb(205, 209, 218)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        StyleBox(_recurrenceInterval); _recurrenceInterval.Width = 52; _recurrenceInterval.Text = (task?.RecurrenceInterval ?? 1).ToString();
        _recurrenceInterval.PreviewTextInput += (_, e) => e.Handled = e.Text.Any(character => !char.IsDigit(character));
        _recurrenceUnit.Width = 115; _recurrenceUnit.Height = 32; _recurrenceUnit.Margin = new Thickness(7, 0, 0, 0);
        _recurrenceUnit.Style = (Style)System.Windows.Application.Current.FindResource("JeyModelComboBoxStyle");
        _recurrenceUnit.Items.Add(new ComboBoxItem { Content = "dia(s)", Tag = "day" });
        _recurrenceUnit.Items.Add(new ComboBoxItem { Content = "semana(s)", Tag = "week" });
        _recurrenceUnit.Items.Add(new ComboBoxItem { Content = "mês(es)", Tag = "month" });
        _recurrenceUnit.SelectedIndex = task?.RecurrenceUnit switch { "week" => 1, "month" => 2, _ => 0 };
        _recurrenceUnit.SelectionChanged += (_, _) => _recurrenceWeekdays.ForEach(check => check.IsEnabled = RecurrenceUnit == "day");
        recurrenceRow.Children.Add(_recurrenceInterval); recurrenceRow.Children.Add(_recurrenceUnit);
        recurrenceRow.Children.Add(new TextBlock { Text = "entre ocorrências", Foreground = new SolidColorBrush(Color.FromRgb(175, 180, 190)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        _recurrenceOptions.Children.Add(recurrenceRow);
        _recurrenceOptions.Children.Add(new TextBlock { Text = "Nos dias da semana (opcional, para recorrência diária):", Foreground = new SolidColorBrush(Color.FromRgb(175, 180, 190)), FontSize = 10, Margin = new Thickness(0, 2, 0, 3) });
        var weekdaysRow = new WrapPanel();
        foreach (var (day, label) in new[] { (DayOfWeek.Monday, "Seg"), (DayOfWeek.Tuesday, "Ter"), (DayOfWeek.Wednesday, "Qua"), (DayOfWeek.Thursday, "Qui"), (DayOfWeek.Friday, "Sex"), (DayOfWeek.Saturday, "Sáb"), (DayOfWeek.Sunday, "Dom") })
        {
            var check = new System.Windows.Controls.CheckBox { Content = label, Tag = day, IsChecked = task?.RecurrenceWeekdays?.Contains(day) == true, Margin = new Thickness(0, 2, 9, 2), Foreground = new SolidColorBrush(Color.FromRgb(205, 209, 218)), FontSize = 10 };
            _recurrenceWeekdays.Add(check); weekdaysRow.Children.Add(check);
        }
        _recurrenceWeekdays.ForEach(check => check.IsEnabled = RecurrenceUnit == "day");
        _recurrenceOptions.Children.Add(weekdaysRow);
        _recurrenceOptions.Children.Add(Label("Encerrar após (opcional)"));
        _recurrenceEndDate.Language = System.Windows.Markup.XmlLanguage.GetLanguage("pt-BR");
        _recurrenceEndDate.SelectedDate = task?.RecurrenceEndDate?.ToLocalTime().Date;
        _recurrenceEndDate.Margin = new Thickness(0, 3, 0, 0); _recurrenceEndDate.Width = 150; _recurrenceEndDate.HorizontalAlignment = HorizontalAlignment.Left;
        _recurrenceOptions.Children.Add(_recurrenceEndDate);
        panel.Children.Add(_recurrenceOptions);
        panel.Children.Add(Label("Descrição"));
        StyleBox(_description); _description.AcceptsReturn = true; _description.TextWrapping = TextWrapping.Wrap; _description.Height = 100; _description.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _description.Text = task?.Description ?? initialDescription; _description.Margin = new Thickness(0, 4, 0, 10); panel.Children.Add(_description);
        panel.Children.Add(Label("Tags"));
        _selectedTags.AddRange((task?.Tags ?? []).Where(tag => !string.IsNullOrWhiteSpace(tag)).Distinct(StringComparer.OrdinalIgnoreCase));
        _availableTags.AddRange((suggestedTags ?? []).Concat(_selectedTags).Where(tag => !string.IsNullOrWhiteSpace(tag)).Distinct(StringComparer.OrdinalIgnoreCase));
        _tagOptions.Margin = new Thickness(0, 5, 0, 10);
        RenderTagOptions();
        panel.Children.Add(_tagOptions);
        if (connectedPeers is { Count: > 0 })
        {
            panel.Children.Add(Label(task is null ? "Criar em" : "Mover para"));
            _destinationPicker = new ComboBox
            {
                Height = 36, Margin = new Thickness(0, 4, 0, 12),
                Style = (Style)System.Windows.Application.Current.FindResource("JeyModelComboBoxStyle"),
                ToolTip = task is null ? "Escolha em qual computador a nova tarefa será criada" : "Escolha o computador para onde esta tarefa será movida"
            };
            _destinationPicker.Items.Add(CreateDestinationItem("Este computador", null, TodoTaskComputerPalette.Local));
            for (var index = 0; index < connectedPeers.Count; index++)
            {
                var peer = connectedPeers[index];
                _destinationPicker.Items.Add(CreateDestinationItem(peer.Name, peer.Id, TodoTaskComputerPalette.Remote(index)));
            }
            _destinationPicker.SelectedIndex = selectedPeerId is null ? 0 : connectedPeers.ToList().FindIndex(peer => peer.Id == selectedPeerId) + 1;
            if (_destinationPicker.SelectedIndex < 0) _destinationPicker.SelectedIndex = 0;
            panel.Children.Add(_destinationPicker);
        }
        panel.Children.Add(Label("Checklist (peso de cada etapa no progresso)"));
        _checklistPanel.Margin = new Thickness(0, 5, 0, 12); panel.Children.Add(_checklistPanel);
        foreach (var entry in task?.Checklist ?? []) AddChecklistRow(entry.Title, entry.Weight, entry.IsCompleted);
        AddChecklistRow("", 0, false);
        var resourcesPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var resources = new Expander
        {
            Header = "Links e anexos (opcional)",
            IsExpanded = !string.IsNullOrWhiteSpace(task?.Urls) || !string.IsNullOrWhiteSpace(task?.Attachments) ||
                         !string.IsNullOrWhiteSpace(initialUrls) || !string.IsNullOrWhiteSpace(initialAttachments),
            Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)),
            FontSize = 12
        };
        var resourceFields = new StackPanel { Margin = new Thickness(16, 8, 0, 0) };
        resourceFields.Children.Add(Label("URLs (uma por linha)"));
        StyleBox(_urls); _urls.FontSize = 11; _urls.Text = task?.Urls ?? initialUrls; _urls.Height = 36; _urls.AcceptsReturn = true; _urls.TextWrapping = TextWrapping.Wrap; _urls.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _urls.Margin = new Thickness(0, 4, 0, 8); resourceFields.Children.Add(_urls);
        var linkedHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        linkedHeader.Children.Add(Label("Tarefas vinculadas"));
        var addTaskLink = CreateButton("\uE71B");
        addTaskLink.FontFamily = new FontFamily("Segoe MDL2 Assets");
        addTaskLink.Width = 25; addTaskLink.Height = 23; addTaskLink.Padding = new Thickness(0); addTaskLink.Margin = new Thickness(8, 0, 0, 0);
        addTaskLink.ToolTip = "Vincular outra tarefa";
        System.Windows.Automation.AutomationProperties.SetName(addTaskLink, "Vincular tarefa");
        linkedHeader.Children.Add(addTaskLink);
        resourceFields.Children.Add(linkedHeader);
        _linkedTasksPanel.Margin = new Thickness(0, 4, 0, 8);
        resourceFields.Children.Add(_linkedTasksPanel);
        RenderLinkedTasks();
        addTaskLink.Click += (_, _) =>
        {
            var options = _availableTasks.Where(candidate => candidate.Id != task?.Id && !_linkedTaskIds.Contains(candidate.Id))
                .Select(candidate => new TodoTaskPickerOption(candidate, candidate.CreatedAt)).OrderByDescending(option => option.Task.CreatedAt).ToArray();
            if (options.Length == 0) return;
            var picker = new TodoTaskPickerWindow(options, "Vincular tarefa", "Selecione a tarefa relacionada.", "Vincular");
            picker.Owner = this;
            if (picker.ShowDialog() != true || picker.SelectedTask is not { } selected) return;
            _linkedTaskIds.Add(selected.Id);
            RenderLinkedTasks();
        };
        var attachmentsHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        attachmentsHeader.Children.Add(Label("Anexos"));
        var addAttachment = CreateButton("+");
        addAttachment.Width = 24; addAttachment.Height = 22; addAttachment.Padding = new Thickness(0);
        addAttachment.Margin = new Thickness(8, 0, 0, 0); addAttachment.FontSize = 14;
        addAttachment.ToolTip = "Adicionar arquivo";
        System.Windows.Automation.AutomationProperties.SetName(addAttachment, "Adicionar arquivo");
        attachmentsHeader.Children.Add(addAttachment);
        resourceFields.Children.Add(attachmentsHeader);
        StyleBox(_attachments); _attachments.FontSize = 11; _attachments.Height = 32; _attachments.AcceptsReturn = true; _attachments.TextWrapping = TextWrapping.Wrap; _attachments.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _attachments.ToolTip = "Copie arquivos no Explorador e pressione Ctrl+V aqui para adicionar os caminhos.";
        _attachments.Text = task?.Attachments ?? initialAttachments; _attachments.Margin = new Thickness(0, 4, 0, 5); resourceFields.Children.Add(_attachments);
        _attachments.PreviewKeyDown += Attachments_PreviewKeyDown;
        addAttachment.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Selecionar anexos" };
            if (picker.ShowDialog(this) != true) return;
            var paths = _attachments.Text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).ToList();
            paths.AddRange(picker.FileNames.Where(path => !paths.Contains(path, StringComparer.OrdinalIgnoreCase)));
            _attachments.Text = string.Join(Environment.NewLine, paths);
        };
        resources.Content = resourceFields;
        resourcesPanel.Children.Add(resources);
        panel.Children.Add(resourcesPanel);
        panel.Children.Add(Label("Prioridade"));
        var categories = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 12) };
        foreach (var category in new[] { "Vermelho", "Laranja", "Amarelo", "Verde" })
        {
            var choice = new Button
            {
                Width = 30, Height = 30, Margin = new Thickness(0, 0, 9, 0), Padding = new Thickness(0),
                Background = CategoryBrush(category), BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)), ToolTip = category
            };
            System.Windows.Automation.AutomationProperties.SetName(choice, $"Prioridade {category}");
            choice.Click += (_, _) => SelectCategory(category);
            choice.PreviewKeyDown += PriorityButton_PreviewKeyDown;
            _categoryButtons.Add(category, choice);
            categories.Children.Add(choice);
        }
        panel.Children.Add(categories);
        var reminderHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var reminderLabel = Label("Lembrete por intervalo (opcional)");
        reminderHeader.Children.Add(reminderLabel);
        var scheduleButton = CreateButton("\uE823");
        scheduleButton.FontFamily = new FontFamily("Segoe MDL2 Assets");
        scheduleButton.Width = 30; scheduleButton.Height = 28; scheduleButton.Padding = new Thickness(0);
        scheduleButton.ToolTip = "Agendar lembrete por data e horário";
        System.Windows.Automation.AutomationProperties.SetName(scheduleButton, "Agendar lembrete");
        panel.Children.Add(reminderHeader);
        StyleBox(_reminderInterval);
        _reminderInterval.Text = task?.ReminderIntervalMinutes?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? "";
        _reminderInterval.Margin = new Thickness(0, 4, 0, 8);
        _reminderInterval.ToolTip = "Informe um intervalo entre 1 e 10080 minutos.";
        _reminderInterval.PreviewTextInput += (_, e) => e.Handled = e.Text.Any(character => !char.IsDigit(character));
        System.Windows.DataObject.AddPastingHandler(_reminderInterval, (_, e) =>
        {
            if (e.DataObject.GetDataPresent(System.Windows.DataFormats.Text) && e.DataObject.GetData(System.Windows.DataFormats.Text) is string value && value.All(char.IsDigit)) return;
            e.CancelCommand();
        });
        var intervalRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _reminderInterval.Margin = new Thickness(0, 4, 0, 0);
        DockPanel.SetDock(scheduleButton, Dock.Right); intervalRow.Children.Add(scheduleButton);
        intervalRow.Children.Add(_reminderInterval);
        panel.Children.Add(intervalRow);

        // DatePicker's calendar is hosted in its own popup. Set its language explicitly
        // so weekday/month names render correctly even when the host thread culture differs.
        _reminderDate.Language = System.Windows.Markup.XmlLanguage.GetLanguage("pt-BR");
        _reminderDate.SelectedDate = task?.ScheduledReminderAt?.ToLocalTime().Date;
        _criticalReminder.Content = task?.IsRecurring == true
            ? "Notificação máxima no horário escolhido: som e popup até dispensar"
            : "Notificação máxima: som e popup até dispensar";
        _criticalReminder.IsChecked = task?.IsCriticalReminder == true;
        _criticalReminder.Foreground = new SolidColorBrush(Color.FromRgb(255, 190, 120));
        _criticalReminder.Margin = new Thickness(0, 8, 0, 0);
        _criticalReminder.Style = (Style)System.Windows.Application.Current.FindResource("CompactToggleCheckBoxStyle");
        var scheduleContent = new StackPanel { Margin = new Thickness(12) };
        System.Windows.Documents.TextElement.SetFontFamily(scheduleContent, new FontFamily("Segoe UI"));
        scheduleContent.Language = System.Windows.Markup.XmlLanguage.GetLanguage("pt-BR");
        _reminderDateLabel = new TextBlock { Text = "Data do lembrete", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold };
        scheduleContent.Children.Add(_reminderDateLabel);
        _reminderDate.Margin = new Thickness(0, 5, 0, 0);
        scheduleContent.Children.Add(_reminderDate);
        scheduleContent.Children.Add(new TextBlock { Text = "Horário", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        StyleBox(_reminderTime); _reminderTime.Text = task?.RecurringReminderTime ?? task?.ScheduledReminderAt?.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "09:00";
        _reminderTime.Margin = new Thickness(0, 4, 0, 0); _reminderTime.ToolTip = "Use o formato 24 horas, por exemplo 14:30.";
        scheduleContent.Children.Add(_reminderTime);
        _recurringReminderWeekdaysPanel.Children.Add(new TextBlock { Text = "Dias do lembrete recorrente", Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) });
        var recurringReminderDaysRow = new WrapPanel();
        var storedReminderDays = task?.RecurringReminderWeekdays ?? [];
        foreach (var (day, label) in new[] { (DayOfWeek.Monday, "Seg"), (DayOfWeek.Tuesday, "Ter"), (DayOfWeek.Wednesday, "Qua"), (DayOfWeek.Thursday, "Qui"), (DayOfWeek.Friday, "Sex"), (DayOfWeek.Saturday, "Sáb"), (DayOfWeek.Sunday, "Dom") })
        {
            var check = new System.Windows.Controls.CheckBox { Content = label, Tag = day, IsChecked = storedReminderDays.Count == 0 || storedReminderDays.Contains(day), Margin = new Thickness(0, 2, 9, 2), Foreground = new SolidColorBrush(Color.FromRgb(205, 209, 218)), FontSize = 10 };
            _recurringReminderWeekdays.Add(check); recurringReminderDaysRow.Children.Add(check);
        }
        _recurringReminderWeekdaysPanel.Children.Add(recurringReminderDaysRow);
        scheduleContent.Children.Add(_recurringReminderWeekdaysPanel);
        scheduleContent.Children.Add(_criticalReminder);
        var scheduleActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var clearSchedule = CreateButton("Limpar");
        clearSchedule.Click += (_, _) => { _reminderDate.SelectedDate = null; if (!IsRecurring) _criticalReminder.IsChecked = false; };
        var applySchedule = CreateButton("Concluir");
        scheduleActions.Children.Add(clearSchedule); scheduleActions.Children.Add(applySchedule);
        scheduleContent.Children.Add(scheduleActions);
        UpdateReminderScheduleMode();
        var schedulePopup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = scheduleButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false, AllowsTransparency = true,
            Child = new Border { Language = System.Windows.Markup.XmlLanguage.GetLanguage("pt-BR"), Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), BorderBrush = new SolidColorBrush(Color.FromRgb(72, 77, 89)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = scheduleContent }
        };
        scheduleButton.Click += (_, _) => { UpdateReminderScheduleMode(); schedulePopup.IsOpen = true; };
        applySchedule.Click += (_, _) => schedulePopup.IsOpen = false;
        _validation.Foreground = new SolidColorBrush(Color.FromRgb(255, 145, 135));
        _validation.FontSize = 11;
        _validation.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(_validation);
        _appendNotice.Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106));
        _appendNotice.FontSize = 11;
        _appendNotice.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(_appendNotice);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = CreateButton("Cancelar"); cancel.Click += (_, _) => { DialogResult = false; Close(); };
        var save = CreateButton("Salvar"); save.IsDefault = true; save.Click += (_, _) =>
        {
            if (TaskTitle.Length == 0) { _validation.Text = "Informe um título."; _title.Focus(); return; }
            if (!string.IsNullOrWhiteSpace(_reminderInterval.Text) && (ReminderIntervalMinutes is null or < 1 or > 10080))
            {
                _validation.Text = "Informe um intervalo entre 1 e 10080 minutos.";
                _reminderInterval.Focus();
                return;
            }
            if (HasInvalidReminderTime)
            {
                _validation.Text = "Informe um horário válido no formato 24 horas, como 14:30.";
                _reminderTime.Focus();
                schedulePopup.IsOpen = true;
                return;
            }
            if (IsCriticalReminder && ScheduledReminderAt is null && !IsRecurring)
            {
                _validation.Text = "Defina data e horário para ativar a notificação máxima.";
                schedulePopup.IsOpen = true;
                return;
            }
            if (IsCriticalReminder && IsRecurring && RecurringReminderTime is null)
            {
                _validation.Text = "Informe um horário válido para o lembrete recorrente (HH:mm).";
                schedulePopup.IsOpen = true;
                _reminderTime.Focus();
                return;
            }
            if (IsRecurring && (RecurrenceInterval is < 1 or > 365))
            {
                _validation.Text = "Informe uma recorrência entre 1 e 365 dias, semanas ou meses.";
                _recurrenceInterval.Focus();
                return;
            }
            var checklist = Checklist;
            if (checklist.Count > 0 && (checklist.Any(entry => entry.Weight < 0 || entry.Weight > 100) || checklist.Sum(entry => entry.Weight) != 100m))
            {
                _validation.Text = "Os pesos das etapas precisam somar 100%.";
                return;
            }
            DialogResult = true; Close();
        };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons); Content = panel;
        _tabOrderTail.AddRange([resources, _urls, addAttachment, _attachments, cancel, save]);
        ApplyTaskTabOrder();
        SelectCategory(task?.CategoryColor ?? "Verde");
        Loaded += (_, _) =>
        {
            FocusInitialField();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(FocusInitialField));
        };
        PreviewKeyDown += TodoTaskEditWindow_PreviewKeyDown;
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _description.Focus(); } };
        _description.KeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
    }

    private void UpdateReminderScheduleMode()
    {
        var recurring = IsRecurring;
        if (_reminderDateLabel is not null) _reminderDateLabel.Visibility = recurring ? Visibility.Collapsed : Visibility.Visible;
        _reminderDate.Visibility = recurring ? Visibility.Collapsed : Visibility.Visible;
        _recurringReminderWeekdaysPanel.Visibility = recurring ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderTagOptions()
    {
        _tagOptions.Children.Clear();
        foreach (var tag in _availableTags.ToArray())
        {
            var color = TodoTaskTagPalette.ColorFor(tag);
            var selected = _selectedTags.Contains(tag, StringComparer.OrdinalIgnoreCase);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var select = new Button
            {
                Content = tag, Padding = new Thickness(9, 4, 9, 4), Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(selected ? color : Color.FromRgb(190, 194, 204)),
                BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0),
                FocusVisualStyle = null, FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand
            };
            select.Click += (_, _) =>
            {
                if (!_selectedTags.Remove(tag)) _selectedTags.Add(tag);
                RenderTagOptions();
            };
            var remove = new Button
            {
                Content = "×", Padding = new Thickness(5, 3, 5, 3), Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
                BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null,
                FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"Remover {tag} das sugestões"
            };
            remove.Click += (_, _) =>
            {
                _availableTags.RemoveAll(existing => string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase));
                _hideTagSuggestion?.Invoke(tag);
                RenderTagOptions();
            };
            row.Children.Add(select);
            row.Children.Add(remove);
            _tagOptions.Children.Add(new Border
            {
                Child = row, CornerRadius = new CornerRadius(12),
                BorderBrush = new SolidColorBrush(Color.FromArgb(170, color.R, color.G, color.B)),
                BorderThickness = new Thickness(1), Background = selected
                    ? new SolidColorBrush(Color.FromArgb(70, color.R, color.G, color.B))
                    : new SolidColorBrush(Color.FromRgb(36, 39, 48)),
                Margin = new Thickness(0, 0, 6, 5), ClipToBounds = true
            });
        }

        if (_newTagInput is null)
        {
            var add = new Button
            {
                Content = "+ Nova tag", Padding = new Thickness(10, 5, 10, 5),
                Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)),
                Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(75, 85, 66)), BorderThickness = new Thickness(1),
                FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand
            };
            add.Click += (_, _) =>
            {
                _newTagInput = new TextBox { Width = 115, Height = 28, Padding = new Thickness(7, 3, 7, 3),
                    Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)), Foreground = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(75, 85, 66)), FontSize = 11,
                    ToolTip = "Digite o nome da tag e pressione Enter" };
                _newTagInput.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) { e.Handled = true; AddNewTag(); }
                    else if (e.Key == Key.Escape) { _newTagInput = null; RenderTagOptions(); }
                };
                RenderTagOptions();
                _newTagInput?.Focus();
            };
            _tagOptions.Children.Add(new Border { Child = add, CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 0, 6, 5) });
        }
        else
        {
            _tagOptions.Children.Add(new Border { Child = _newTagInput, CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 6, 5) });
        }
    }

    private void RenderLinkedTasks()
    {
        _linkedTasksPanel.Children.Clear();
        foreach (var id in _linkedTaskIds.ToArray())
        {
            var linked = _availableTasks.FirstOrDefault(candidate => candidate.Id == id);
            if (linked is null) continue;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = $"{TodoTaskDisplay.Reference(linked)} {linked.Title}", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 270, VerticalAlignment = VerticalAlignment.Center });
            var remove = CreateButton("×");
            remove.Width = 22; remove.Height = 20; remove.Padding = new Thickness(0); remove.Margin = new Thickness(6, 0, 0, 0); remove.ToolTip = "Remover vínculo";
            remove.Click += (_, _) => { _linkedTaskIds.Remove(id); RenderLinkedTasks(); };
            row.Children.Add(remove);
            _linkedTasksPanel.Children.Add(row);
        }
    }

    private void AddNewTag()
    {
        var tag = _newTagInput?.Text.Trim();
        if (string.IsNullOrWhiteSpace(tag) || tag.Length > 40 || tag.Contains(',') || tag.Contains(';') || tag.Contains('\n')) return;
        var existing = _availableTags.FirstOrDefault(candidate => string.Equals(candidate, tag, StringComparison.OrdinalIgnoreCase));
        tag = existing ?? tag;
        if (!_selectedTags.Contains(tag, StringComparer.OrdinalIgnoreCase) && _selectedTags.Count < 20) _selectedTags.Add(tag);
        if (!_availableTags.Contains(tag, StringComparer.OrdinalIgnoreCase)) _availableTags.Add(tag);
        _newTagInput = null;
        RenderTagOptions();
    }

    public IReadOnlyList<string> AppendCapturedContent(TodoTaskClipboardCapture capture)
    {
        var changes = new List<string>();
        if (!string.IsNullOrWhiteSpace(capture.Description))
        {
            var text = capture.Description.Trim();
            if (!_description.Text.Contains(text, StringComparison.Ordinal))
            {
                _description.Text = string.IsNullOrWhiteSpace(_description.Text)
                    ? text
                    : $"{_description.Text.TrimEnd()}{Environment.NewLine}{Environment.NewLine}{text}";
                changes.Add("texto acrescentado à descrição");
            }
        }

        if (!string.IsNullOrWhiteSpace(capture.Urls))
        {
            var appended = AppendLines(_urls.Text, capture.Urls);
            if (!string.Equals(appended, _urls.Text, StringComparison.Ordinal))
            {
                _urls.Text = appended;
                changes.Add("URL adicionada");
            }
        }

        if (!string.IsNullOrWhiteSpace(capture.Attachments))
        {
            var appended = AppendLines(_attachments.Text, capture.Attachments);
            if (!string.Equals(appended, _attachments.Text, StringComparison.Ordinal))
            {
                _attachments.Text = appended;
                changes.Add("anexo adicionado");
            }
        }

        _appendNotice.Text = changes.Count == 0
            ? "Esse conteúdo já está nos campos desta tarefa."
            : $"Conteúdo adicionado: {string.Join(", ", changes)}. Salve para aplicar.";
        return changes;
    }

    private static string AppendLines(string existing, string additions)
    {
        var lines = existing.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var known = lines.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lines.AddRange(additions.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(known.Add));
        return string.Join(Environment.NewLine, lines);
    }

    private void FocusInitialField()
    {
        if (!IsVisible) return;
        if (TodoTaskWindowFocusPolicy.ShouldActivateWindow(IsVisible, IsActive)) Activate();
        _title.Focus();
        Keyboard.Focus(_title);
    }

    private static ComboBoxItem CreateDestinationItem(string name, string? peerId, Color color)
        => new()
        {
            Tag = peerId,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(color), Margin = new Thickness(0, 0, 9, 0) },
                    new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            }
        };

    private void Attachments_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.V || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;

        try
        {
            if (!System.Windows.Clipboard.ContainsFileDropList()) return;
            var copiedPaths = System.Windows.Clipboard.GetFileDropList().Cast<string>().ToList();
            if (copiedPaths.Count == 0) return;

            var paths = _attachments.Text.Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            foreach (var path in copiedPaths)
                if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path);

            _attachments.Text = string.Join(Environment.NewLine, paths);
            _attachments.CaretIndex = _attachments.Text.Length;
            _attachments.ScrollToEnd();
            e.Handled = true;
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
        {
            // Keep the normal text paste behavior if the clipboard is temporarily unavailable.
        }
    }

    private void AddChecklistRow(string title, decimal weight, bool completed, int? insertIndex = null)
    {
        var titleBox = new TextBox
        {
            MinWidth = 0, MinHeight = 31, MaxHeight = 64, VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 12, Padding = new Thickness(6), TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        StyleBox(titleBox); titleBox.FontSize = 12; titleBox.Padding = new Thickness(6); titleBox.Text = title;
        titleBox.PreviewKeyDown += ChecklistField_PreviewKeyDown;
        var weightBox = new TextBox { Width = 66, Height = 31, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), ToolTip = "Peso percentual" };
        StyleBox(weightBox); weightBox.FontSize = 12; weightBox.Padding = new Thickness(5, 4, 5, 4);
        weightBox.Text = weight.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        (TextBox Title, TextBox Weight, bool Completed) row = (titleBox, weightBox, completed);
        var rowPosition = insertIndex is { } requestedIndex ? Math.Clamp(requestedIndex, 0, _checklistRows.Count) : _checklistRows.Count;
        _checklistRows.Insert(rowPosition, row);
        var line = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBox.Margin = new Thickness(0, 0, 4, 0);
        line.Children.Add(titleBox);
        Grid.SetColumn(weightBox, 1); line.Children.Add(weightBox);
        var percentLabel = new TextBlock { Text = "%", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        Grid.SetColumn(percentLabel, 2); line.Children.Add(percentLabel);
        _checklistPanel.Children.Insert(rowPosition, line);
        ApplyTaskTabOrder();
        titleBox.TextChanged += (_, _) =>
        {
            if (_updatingChecklistRows) return;
            if (ReferenceEquals(titleBox, _checklistRows.LastOrDefault().Title) && !string.IsNullOrWhiteSpace(titleBox.Text))
            {
                RedistributeChecklistWeights(); AddChecklistRow("", 0, false);
            }
            else if (string.IsNullOrWhiteSpace(titleBox.Text) && _checklistRows.Count > 1 && !ReferenceEquals(titleBox, _checklistRows.Last().Title))
            {
                _checklistRows.Remove(row); _checklistPanel.Children.Remove(line); RedistributeChecklistWeights();
            }
        };
        weightBox.LostFocus += (_, _) => CommitChecklistWeight(weightBox);
        weightBox.PreviewKeyDown += ChecklistField_PreviewKeyDown;
        weightBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            CommitChecklistWeight(weightBox);
        };
    }

    private bool _updatingChecklistRows;

    private void ChecklistField_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not TextBox currentBox) return;
        if (e.Key is Key.Up or Key.Down)
        {
            var currentIndex = _checklistRows.FindIndex(row => ReferenceEquals(row.Title, currentBox) || ReferenceEquals(row.Weight, currentBox));
            var targetIndex = currentIndex + (e.Key == Key.Up ? -1 : 1);
            if (currentIndex >= 0)
            {
                if (targetIndex >= 0 && targetIndex < _checklistRows.Count)
                {
                    e.Handled = true;
                    var isWeight = ReferenceEquals(_checklistRows[currentIndex].Weight, currentBox);
                    var targetBox = isWeight ? _checklistRows[targetIndex].Weight : _checklistRows[targetIndex].Title;
                    targetBox.Focus();
                    targetBox.CaretIndex = targetBox.Text.Length;
                }
                else
                {
                    e.Handled = NavigateVertical(e.Key == Key.Up ? -1 : 1, currentBox);
                }
            }
            return;
        }

        if (e.Key == Key.Right && _checklistRows.Any(row => ReferenceEquals(row.Title, currentBox)) &&
            currentBox.SelectionLength == 0 && currentBox.CaretIndex >= currentBox.Text.Length)
        {
            var row = _checklistRows.First(row => ReferenceEquals(row.Title, currentBox));
            e.Handled = true;
            row.Weight.Focus();
            row.Weight.SelectAll();
            return;
        }
        if (e.Key == Key.Left && _checklistRows.Any(row => ReferenceEquals(row.Weight, currentBox)) &&
            currentBox.SelectionLength == 0 && currentBox.CaretIndex == 0)
        {
            var row = _checklistRows.First(row => ReferenceEquals(row.Weight, currentBox));
            e.Handled = true;
            row.Title.Focus();
            row.Title.CaretIndex = row.Title.Text.Length;
            return;
        }

        var titleRowIndex = _checklistRows.FindIndex(row => ReferenceEquals(row.Title, currentBox));
        if (titleRowIndex < 0) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (titleRowIndex + 1 >= _checklistRows.Count && !string.IsNullOrWhiteSpace(currentBox.Text))
                AddChecklistRow("", 0, false);
            if (titleRowIndex + 1 < _checklistRows.Count)
            {
                _checklistRows[titleRowIndex + 1].Title.Focus();
                _checklistRows[titleRowIndex + 1].Title.CaretIndex = _checklistRows[titleRowIndex + 1].Title.Text.Length;
            }
            return;
        }

        if (e.Key != Key.V || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        try
        {
            if (!System.Windows.Clipboard.ContainsText()) return;
            var pastedLines = System.Windows.Clipboard.GetText().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (pastedLines.Length < 2) return;

            var rowIndex = titleRowIndex;
            var prefix = currentBox.Text[..currentBox.SelectionStart];
            var suffix = currentBox.Text[(currentBox.SelectionStart + currentBox.SelectionLength)..];
            _updatingChecklistRows = true;
            currentBox.Text = prefix + pastedLines[0];
            for (var index = 1; index < pastedLines.Length; index++)
                AddChecklistRow(pastedLines[index], 0, false, rowIndex + index);
            var insertedRows = pastedLines.Length - 1;
            var suffixTarget = _checklistRows[rowIndex + insertedRows].Title;
            suffixTarget.Text += suffix;
            _updatingChecklistRows = false;

            RedistributeChecklistWeights();
            var nextRow = Math.Min(rowIndex + insertedRows + 1, _checklistRows.Count - 1);
            _checklistRows[nextRow].Title.Focus();
            _checklistRows[nextRow].Title.CaretIndex = _checklistRows[nextRow].Title.Text.Length;
            e.Handled = true;
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
        {
            // Let the TextBox handle paste if the clipboard is temporarily unavailable.
        }
    }

    private void RedistributeChecklistWeights()
    {
        var active = _checklistRows.Where(row => !string.IsNullOrWhiteSpace(row.Title.Text)).ToList();
        if (active.Count == 0) return;
        var baseWeight = decimal.Floor(100m / active.Count * 100m) / 100m;
        _updatingChecklistRows = true;
        for (var i = 0; i < active.Count; i++) active[i].Weight.Text = (i == active.Count - 1 ? 100m - baseWeight * (active.Count - 1) : baseWeight).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        _updatingChecklistRows = false;
    }

    private void CommitChecklistWeight(TextBox changedBox)
    {
        if (_updatingChecklistRows || !decimal.TryParse(changedBox.Text, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.CurrentCulture, out var requestedWeight)) return;
        var active = _checklistRows.Where(row => !string.IsNullOrWhiteSpace(row.Title.Text)).ToList();
        var changedIndex = active.FindIndex(row => ReferenceEquals(row.Weight, changedBox));
        if (changedIndex < 0) return;
        var weights = TodoTaskChecklistWeightPolicy.RebalanceAfterEdit(active.Select(row =>
            decimal.TryParse(row.Weight.Text, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.CurrentCulture, out var currentWeight) ? currentWeight : 0m).ToArray(),
            changedIndex, requestedWeight);
        _updatingChecklistRows = true;
        for (var i = 0; i < active.Count; i++)
            active[i].Weight.Text = weights[i].ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        _updatingChecklistRows = false;
    }

    private void TodoTaskEditWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            return;
        }

        if (e.Key is not (Key.Up or Key.Down)) return;
        if (Keyboard.FocusedElement is ComboBox comboBox && ReferenceEquals(comboBox, _destinationPicker))
        {
            e.Handled = NavigateVertical(e.Key == Key.Up ? -1 : 1, comboBox);
            return;
        }
        if (Keyboard.FocusedElement is TextBox { AcceptsReturn: true } textBox)
        {
            var currentLine = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
            var atBoundary = e.Key == Key.Up ? currentLine == 0 : currentLine >= textBox.LineCount - 1;
            if (!atBoundary) return;
        }

        e.Handled = NavigateVertical(e.Key == Key.Up ? -1 : 1, Keyboard.FocusedElement as UIElement);
    }

    private bool NavigateVertical(int direction, UIElement? current)
    {
        if (current is null) return false;
        UIElement? target = null;
        if (ReferenceEquals(current, _title))
            target = direction > 0 ? _description : null;
        else if (ReferenceEquals(current, _description))
            target = direction > 0 ? (UIElement?)_destinationPicker ?? _checklistRows.FirstOrDefault().Title : _title;
        else if (_destinationPicker is not null && ReferenceEquals(current, _destinationPicker))
            target = direction > 0 ? _checklistRows.FirstOrDefault().Title : _description;
        else if (_checklistRows.Any(row => ReferenceEquals(row.Title, current) || ReferenceEquals(row.Weight, current)))
            target = direction > 0 ? _categoryButtons["Vermelho"] : (_destinationPicker is not null ? _destinationPicker : _description);
        else if (_categoryButtons.Values.Any(button => ReferenceEquals(button, current)))
            target = direction > 0 ? _reminderInterval : _checklistRows.LastOrDefault().Title;
        else if (ReferenceEquals(current, _reminderInterval))
            target = direction < 0 ? _categoryButtons["Vermelho"] : null;

        if (target is null) return false;
        target.Focus();
        if (target is TextBox textBox) textBox.CaretIndex = direction > 0 ? 0 : textBox.Text.Length;
        return true;
    }

    private void ApplyTaskTabOrder()
    {
        if (_categoryButtons.Count != 4 || _tabOrderTail.Count == 0) return;
        var ordered = new List<UIElement> { _title, _description };
        if (_destinationPicker is not null) ordered.Add(_destinationPicker);
        foreach (var row in _checklistRows)
        {
            ordered.Add(row.Title);
            ordered.Add(row.Weight);
        }
        ordered.AddRange([_categoryButtons["Vermelho"], _categoryButtons["Laranja"], _categoryButtons["Amarelo"], _categoryButtons["Verde"], _reminderInterval]);
        ordered.AddRange(_tabOrderTail);
        for (var index = 0; index < ordered.Count; index++)
            KeyboardNavigation.SetTabIndex(ordered[index], index);
    }

    private void PriorityButton_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not Button current) return;
        var categories = new[] { "Vermelho", "Laranja", "Amarelo", "Verde" };
        var index = Array.FindIndex(categories, category => ReferenceEquals(_categoryButtons[category], current));
        if (e.Key is Key.Left or Key.Right && index >= 0)
        {
            var nextIndex = index + (e.Key == Key.Left ? -1 : 1);
            if (nextIndex >= 0 && nextIndex < categories.Length)
            {
                e.Handled = true;
                SelectCategory(categories[nextIndex]);
                _categoryButtons[categories[nextIndex]].Focus();
            }
            return;
        }
        if (e.Key is Key.Up or Key.Down)
            e.Handled = NavigateVertical(e.Key == Key.Up ? -1 : 1, current);
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), FontSize = 12 };
    private static void StyleBox(TextBox box) { box.Padding = new Thickness(9); box.FontSize = 13; box.Foreground = Brushes.White; box.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)); box.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)); }
    private static Button CreateButton(string text) => new() { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)), Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)), BorderThickness = new Thickness(0) };

    private void SelectCategory(string category)
    {
        _categoryColor = _categoryButtons.ContainsKey(category) ? category : "Verde";
        foreach (var (name, button) in _categoryButtons)
            button.BorderBrush = new SolidColorBrush(name == _categoryColor ? Color.FromRgb(255, 255, 255) : Color.FromRgb(58, 62, 72));
    }

    internal static SolidColorBrush CategoryBrush(string category) => new(category switch
    {
        "Vermelho" => Color.FromRgb(232, 72, 86),
        "Laranja" => Color.FromRgb(255, 140, 0),
        "Amarelo" => Color.FromRgb(255, 204, 0),
        _ => Color.FromRgb(76, 175, 80)
    });
}

internal sealed record TodoTaskPickerOption(TodoTask Task, DateTimeOffset ModifiedAt);

internal sealed class CriticalTaskReminderWindow : Window
{
    public CriticalTaskReminderWindow(TodoTask task, Action openTasks)
    {
        Title = "Lembrete máximo de tarefa";
        Width = 430; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true; Topmost = true; ShowActivated = true;
        Background = new SolidColorBrush(Color.FromRgb(28, 23, 24));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(22) };
        var header = new TextBlock { Text = "⚠  LEMBRETE CRÍTICO", Foreground = new SolidColorBrush(Color.FromRgb(255, 140, 90)), FontSize = 14, FontWeight = FontWeights.Bold };
        panel.Children.Add(header);
        WindowDragBehavior.Attach(this, header);
        panel.Children.Add(new TextBlock { Text = "Não deixe esta tarefa passar", Foreground = Brushes.White, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) });
        panel.Children.Add(new TextBlock { Text = $"{TodoTaskDisplay.Reference(task)} {task.Title}", Foreground = new SolidColorBrush(Color.FromRgb(220, 223, 230)), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        if (task.ScheduledReminderAt is { } scheduled)
            panel.Children.Add(new TextBlock { Text = $"Agendada para {scheduled.ToLocalTime():dd/MM/yyyy 'às' HH:mm}", Foreground = new SolidColorBrush(Color.FromRgb(255, 170, 130)), FontSize = 12, Margin = new Thickness(0, 0, 0, 12) });
        if (!string.IsNullOrWhiteSpace(task.Description))
            panel.Children.Add(new TextBlock { Text = task.Description, Foreground = new SolidColorBrush(Color.FromRgb(170, 175, 186)), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 100, Margin = new Thickness(0, 0, 0, 14) });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var open = new Button { Content = "Abrir tarefas", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(255, 140, 90)), Foreground = Brushes.Black, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => { openTasks(); Close(); };
        var dismiss = new Button { Content = "Dispensar", Padding = new Thickness(12, 8, 12, 8), Background = new SolidColorBrush(Color.FromRgb(55, 55, 62)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        dismiss.Click += (_, _) => Close();
        actions.Children.Add(open); actions.Children.Add(dismiss); panel.Children.Add(actions);
        Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(230, 90, 74)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Background = Background, Child = panel };
    }
}

internal sealed class TodoTaskPickerWindow : Window
{
    private readonly IReadOnlyList<TodoTaskPickerOption> _options;
    private readonly TextBox _search = new();
    private readonly System.Windows.Controls.ListBox _list = new();

    public TodoTask? SelectedTask => (_list.SelectedItem as ListBoxItem)?.Tag is TodoTaskPickerOption option ? option.Task : null;

    public TodoTaskPickerWindow(IReadOnlyList<TodoTaskPickerOption> options, string titleText = "Acrescentar à tarefa",
        string hintText = "Selecione onde acrescentar o conteúdo copiado. As tarefas mais recentemente alteradas aparecem primeiro.",
        string acceptText = "Acrescentar")
    {
        _options = options;
        Title = titleText; Width = 520; Height = 590; MinWidth = 420; MinHeight = 440;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize; ShowInTaskbar = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel { Margin = new Thickness(20) };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var cancel = MakeButton("Cancelar", false); cancel.Click += (_, _) => DialogResult = false; footer.Children.Add(cancel);
        var add = MakeButton(acceptText, true); add.Margin = new Thickness(8, 0, 0, 0); add.Click += (_, _) => AcceptSelection(); footer.Children.Add(add);
        var title = new TextBlock { Text = titleText, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 6) };
        WindowDragBehavior.Attach(this, title);
        DockPanel.SetDock(title, Dock.Top); root.Children.Add(title);
        var hint = new TextBlock { Text = hintText, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(hint, Dock.Top); root.Children.Add(hint);
        _search.Padding = new Thickness(9, 7, 9, 7); _search.FontSize = 13; _search.Foreground = Brushes.White;
        _search.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)); _search.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        _search.Margin = new Thickness(0, 0, 0, 10); _search.ToolTip = "Filtrar por título, descrição ou número";
        _search.TextChanged += (_, _) => RefreshOptions(); DockPanel.SetDock(_search, Dock.Top); root.Children.Add(_search);
        _list.Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)); _list.BorderThickness = new Thickness(0);
        _list.SelectionChanged += (_, _) => { }; _list.MouseDoubleClick += (_, _) => AcceptSelection();
        root.Children.Add(_list);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
            else if (e.Key == Key.Enter && !_search.IsKeyboardFocusWithin) { AcceptSelection(); e.Handled = true; }
            else if (e.Key == Key.Down && _search.IsKeyboardFocusWithin && _list.Items.Count > 0)
            { _list.SelectedIndex = 0; _list.Focus(); e.Handled = true; }
        };
        RefreshOptions();
        Loaded += (_, _) => _search.Focus();
    }

    private void RefreshOptions()
    {
        var query = _search.Text.Trim();
        _list.Items.Clear();
        foreach (var option in _options.Where(option => query.Length == 0 ||
                     option.Task.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                     option.Task.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                     option.Task.TaskNumber.ToString().Contains(query, StringComparison.CurrentCultureIgnoreCase)))
        {
            var body = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
            var task = option.Task;
            body.Children.Add(new TextBlock { Text = $"{TodoTaskDisplay.Reference(task)} {task.Title}", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var modified = option.ModifiedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture);
            var subtitle = string.IsNullOrWhiteSpace(task.Description) ? $"Modificada em {modified}" : $"{task.Description} · Modificada em {modified}";
            body.Children.Add(new TextBlock { Text = subtitle, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) });
            _list.Items.Add(new ListBoxItem { Tag = option, Content = body, Padding = new Thickness(9, 7, 9, 7), Margin = new Thickness(0, 2, 0, 2), Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), BorderBrush = new SolidColorBrush(Color.FromRgb(49, 52, 61)), BorderThickness = new Thickness(1) });
        }
        if (_list.Items.Count > 0 && _list.SelectedIndex < 0) _list.SelectedIndex = 0;
    }

    private void AcceptSelection()
    {
        if (SelectedTask is not null) DialogResult = true;
    }

    private static Button MakeButton(string text, bool primary) => new()
    {
        Content = text, Padding = new Thickness(14, 8, 14, 8),
        Background = new SolidColorBrush(primary ? Color.FromRgb(180, 243, 106) : Color.FromRgb(48, 52, 62)),
        Foreground = primary ? new SolidColorBrush(Color.FromRgb(23, 25, 31)) : Brushes.White,
        BorderThickness = new Thickness(0)
    };
}

internal sealed class TodoTaskPauseWindow : Window
{
    private readonly TextBox _reason = new();
    private readonly TextBox _responsible = new();

    public string Reason => _reason.Text.Trim();
    public string Responsible => _responsible.Text.Trim();

    public TodoTaskPauseWindow(string taskTitle)
    {
        Title = "Pausar tarefa";
        Width = 400; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)); WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var panel = new StackPanel { Margin = new Thickness(22) };
        var heading = new TextBlock { Text = "Pausar tarefa", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) };
        WindowDragBehavior.Attach(this, heading);
        panel.Children.Add(heading);
        panel.Children.Add(new TextBlock { Text = taskTitle, Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });

        panel.Children.Add(Label("Motivo da pausa"));
        StyleBox(_reason); _reason.AcceptsReturn = true; _reason.TextWrapping = TextWrapping.Wrap; _reason.Height = 68; _reason.Margin = new Thickness(0, 4, 0, 12); panel.Children.Add(_reason);
        panel.Children.Add(Label("Responsável"));
        StyleBox(_responsible); _responsible.Margin = new Thickness(0, 4, 0, 8); panel.Children.Add(_responsible);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = CreateDialogButton("Cancelar");
        cancel.Click += (_, _) => { DialogResult = false; Close(); };
        var save = CreateDialogButton("Pausar");
        save.IsDefault = true;
        save.Click += (_, _) =>
        {
            DialogResult = true;
            Close();
        };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => { _reason.Focus(); Keyboard.Focus(_reason); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                DialogResult = false;
            }
            else if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), FontSize = 12 };
    private static void StyleBox(TextBox box) { box.Padding = new Thickness(9); box.FontSize = 13; box.Foreground = Brushes.White; box.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)); box.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)); }
    private static Button CreateDialogButton(string text) => new() { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)), Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)), BorderThickness = new Thickness(0) };
}

internal sealed class TodoTaskSolutionWindow : Window
{
    private readonly TextBox _solution = new();
    public string SolutionDescription => _solution.Text.Trim();

    public TodoTaskSolutionWindow(string taskTitle)
    {
        Title = "Registrar solução";
        Width = 430; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(22) };
        var heading = new TextBlock { Text = "O que foi feito?", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) };
        WindowDragBehavior.Attach(this, heading);
        panel.Children.Add(heading);
        panel.Children.Add(new TextBlock { Text = taskTitle, Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "Descrição breve da solução (opcional)", Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), FontSize = 12 });
        _solution.AcceptsReturn = true; _solution.TextWrapping = TextWrapping.Wrap; _solution.MaxLength = 1000; _solution.Height = 90;
        _solution.Padding = new Thickness(9); _solution.FontSize = 13; _solution.Foreground = Brushes.White;
        _solution.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)); _solution.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        _solution.Margin = new Thickness(0, 4, 0, 12); panel.Children.Add(_solution);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        cancel.Click += (_, _) => { DialogResult = false; Close(); };
        var complete = new Button { Content = "Concluir tarefa", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)), Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)), BorderThickness = new Thickness(0), IsDefault = true };
        complete.Click += (_, _) => { DialogResult = true; Close(); };
        buttons.Children.Add(cancel); buttons.Children.Add(complete); panel.Children.Add(buttons); Content = panel;
        Loaded += (_, _) => { _solution.Focus(); Keyboard.Focus(_solution); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; } };
    }
}

internal sealed class TodoTaskHistoryWindow : Window
{
    private readonly StackPanel _eventList = new();
    private readonly IReadOnlyList<ConversionHistoryEntry> _taskEntries;
    private readonly IReadOnlyList<ConversionHistoryEntry> _seriesEntries;

    public TodoTaskHistoryWindow(string taskTitle, IReadOnlyList<ConversionHistoryEntry> entries,
        IReadOnlyList<ConversionHistoryEntry>? seriesEntries = null, IReadOnlyList<TodoTaskEntry>? occurrences = null)
    {
        _taskEntries = entries;
        _seriesEntries = seriesEntries ?? entries;
        Title = "Histórico da tarefa"; Width = 520; Height = 620; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        var root = new DockPanel { Margin = new Thickness(20) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock { Text = "Histórico da tarefa", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
        header.Children.Add(new TextBlock { Text = taskTitle, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (seriesEntries is not null)
        {
            var fullSeries = new System.Windows.Controls.CheckBox
            {
                Content = "Mostrar histórico completo da recorrência",
                Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)),
                FontSize = 11,
                Margin = new Thickness(0, 8, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            fullSeries.Checked += (_, _) => RefreshEventList();
            fullSeries.Unchecked += (_, _) => RefreshEventList();
            header.Children.Add(fullSeries);
            _seriesToggle = fullSeries;
        }
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var close = new Button { Content = "Fechar", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 12, 0, 0), Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0), IsDefault = true };
        close.Click += (_, _) => { DialogResult = true; Close(); };
        DockPanel.SetDock(close, Dock.Bottom); root.Children.Add(close);
        var content = new StackPanel();
        if (occurrences is { Count: > 0 }) content.Children.Add(CreateRecurrenceTimeline(occurrences));
        _eventList.Margin = new Thickness(0, 10, 0, 0);
        content.Children.Add(_eventList);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content });
        Content = root;
        RefreshEventList();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; DialogResult = true; } };
    }

    private readonly System.Windows.Controls.CheckBox? _seriesToggle;

    private void RefreshEventList()
    {
        _eventList.Children.Clear();
        var entries = _seriesToggle?.IsChecked == true ? _seriesEntries : _taskEntries;
        foreach (var entry in entries.OrderBy(entry => entry.OccurredAt).ThenBy(entry => entry.Id))
        {
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
            item.Children.Add(new TextBlock { Text = $"{entry.OccurredAt.LocalDateTime:g} · {entry.SourceDeviceName ?? entry.Source}", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)) });
            item.Children.Add(new TextBlock { Text = entry.CommandName, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            var details = !string.IsNullOrWhiteSpace(entry.AfterValue) ? entry.AfterValue : entry.BeforeValue;
            if (!string.IsNullOrWhiteSpace(details))
                item.Children.Add(new TextBlock { Text = details, FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            _eventList.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), CornerRadius = new CornerRadius(7), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 3), Child = item });
        }
        if (entries.Count == 0)
            _eventList.Children.Add(new TextBlock { Text = "Ainda não há eventos registrados para esta tarefa.", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
    }

    private static UIElement CreateRecurrenceTimeline(IReadOnlyList<TodoTaskEntry> source)
    {
        var allOccurrences = source.OrderBy(task => task.CreatedAt).ToArray();
        var occurrences = allOccurrences.TakeLast(90).ToArray();
        var checklist = occurrences.SelectMany(task => task.Checklist ?? []).Select(item => item.Title)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        for (var index = 0; index < occurrences.Length; index++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var row = 0; row < checklist.Length + 2; row++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddTimelineCell(grid, "Dia", 0, 0, true);
        AddTimelineCell(grid, "Execução", 0, 1, true);
        for (var index = 0; index < occurrences.Length; index++)
        {
            var occurrence = occurrences[index];
            var status = occurrence.SkippedAt is not null ? "↷" : occurrence.CompletedAt is not null ? "✓" : "·";
            var color = occurrence.SkippedAt is not null ? Color.FromRgb(255, 190, 120)
                : occurrence.CompletedAt is not null ? Color.FromRgb(180, 243, 106) : Color.FromRgb(150, 155, 167);
            var occurrenceDay = occurrence.SkippedAt ?? occurrence.CompletedAt ?? occurrence.CreatedAt;
            AddTimelineCell(grid, occurrenceDay.ToLocalTime().ToString("dd/MM"), index + 1, 0, false);
            AddTimelineCell(grid, status, index + 1, 1, false, color);
            for (var checklistIndex = 0; checklistIndex < checklist.Length; checklistIndex++)
            {
                var step = occurrence.Checklist?.FirstOrDefault(entry => entry.Title.Equals(checklist[checklistIndex], StringComparison.CurrentCultureIgnoreCase));
                AddTimelineCell(grid, step is null ? "—" : step.IsCompleted ? "✓" : "·", index + 1, checklistIndex + 2, false,
                    step?.IsCompleted == true ? Color.FromRgb(180, 243, 106) : Color.FromRgb(120, 125, 137));
            }
        }
        for (var checklistIndex = 0; checklistIndex < checklist.Length; checklistIndex++)
            AddTimelineCell(grid, checklist[checklistIndex], 0, checklistIndex + 2, true);
        var timeline = new StackPanel();
        timeline.Children.Add(new TextBlock
        {
            Text = (allOccurrences.Length > occurrences.Length ? $"Últimas {occurrences.Length} ocorrências · " : string.Empty) + "✓ executada · ↷ pulada · checklist: ✓ feito, · pendente",
            FontSize = 9, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            Margin = new Thickness(2, 0, 0, 5)
        });
        timeline.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = grid });
        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(30, 33, 40)),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 0),
            Child = timeline
        };
    }

    private static void AddTimelineCell(Grid grid, string text, int column, int row, bool label, Color? color = null)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = label ? 9 : 11,
            Foreground = new SolidColorBrush(color ?? (label ? Color.FromRgb(155, 160, 172) : Color.FromRgb(190, 194, 204))),
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text,
            HorizontalAlignment = label ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Margin = new Thickness(2, 3, 2, 3)
        };
        Grid.SetColumn(block, column); Grid.SetRow(block, row); grid.Children.Add(block);
    }
}

internal sealed class TodoTaskPanelWindow : Window
{
    private const string LocalComputerFilter = "__local__";
    private const string AllComputersFilter = "__all__";
    private readonly ObservableCollection<TodoTask> _tasks;
    private readonly UserSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly DesktopTaskApiClient _desktopTaskApi;
    private readonly Action<TodoTask, string?> _complete;
    private readonly Action<TodoTask, string?> _completeWithSolution;
    private readonly Action<TodoTask, string?> _skip;
    private readonly Action<TodoTask, string?> _showTaskHistory;
    private readonly Action<TodoTask, string?> _edit;
    private readonly Action<TodoTask, string?> _duplicate;
    private readonly Action<TodoTask, string?> _delete;
    private readonly Action<TodoTask, string?> _reopen;
    private readonly Action<TodoTask, string?> _pause;
    private readonly Action<TodoTask, string?> _unpause;
    private readonly Action<TodoTask, int, string?> _toggleChecklist;
    private readonly Func<Task> _create;
    private readonly Action _showReport;
    private readonly Action<IReadOnlyList<TodoTaskEntry>> _undo;
    private readonly Button _historyButton;
    private readonly Button _searchButton;
    private readonly Button _undoButton;
    private readonly Button _reportButton;
    private readonly Button _newTaskButton;
    private readonly Button _businessmapButton;
    private readonly Func<Task<IReadOnlyList<BusinessmapTaskCard>>> _loadBusinessmapTasks;
    private readonly System.Windows.Threading.DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly TextBlock _title;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _taskScrollViewer = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Dictionary<(string TaskId, string PeerId), Border> _taskCards = [];
    private readonly StackPanel _tagFilterContainer = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly WrapPanel _tagFilterOptions = new();
    private readonly HashSet<string> _selectedTagFilters = new(StringComparer.OrdinalIgnoreCase);
    private string _tagFilterOptionsKey = string.Empty;
    private readonly TextBox _historySearchBox = new() { Height = 32, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed, ToolTip = "Buscar em tarefas, checklist, arquivos e URLs" };
    private readonly TextBox _taskSearchBox = new() { Height = 32, Padding = new Thickness(9, 5, 9, 5), FontSize = 12, Visibility = Visibility.Collapsed, ToolTip = "Buscar em tarefas, checklist, arquivos e URLs" };
    private readonly System.Windows.Controls.CheckBox _includeHistoryToggle = new() { Content = "Incluir histórico", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly StackPanel _taskSearchPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly System.Windows.Threading.DispatcherTimer _taskSearchDebounce = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly TextBlock _historySearchLabel = new() { Text = "Buscar no histórico", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(0, 0, 0, 3), Visibility = Visibility.Collapsed };
    private readonly ComboBox _historyPeriodFilter = new() { Height = 32, Width = 100, Margin = new Thickness(8, 0, 0, 8), Visibility = Visibility.Collapsed, ToolTip = "Filtrar pela data de conclusão" };
    private readonly System.Windows.Threading.DispatcherTimer _historySearchDebounce = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly ComboBox _computerFilter = new() { Height = 36, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly Button _refreshRemoteButton = new() { Content = "Atualizar", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(8, 0, 0, 8), Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
    private readonly System.Windows.Threading.DispatcherTimer _remoteRefreshTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly List<RemoteTodoTask> _remoteTasks = [];
    private readonly List<DesktopPairedPeer> _onlinePeers = [];
    private string _selectedComputerId = LocalComputerFilter;
    private bool _loadingRemoteTasks;
    private bool _remoteRefreshQueued;
    private string? _remoteTaskError;
    private List<TodoTaskEntry>? _pendingUndoSnapshot;
    private List<TodoTaskEntry>? _undoSnapshot;
    private bool _showHistory;
    private bool _searchOpen;
    private bool _searchIncludesHistory;
    private bool _modalChildActive;
    private bool _businessmapEnabled;
    private bool _showBusinessmap;
    private bool _loadingBusinessmap;
    private string? _businessmapError;
    private List<BusinessmapTaskCard> _businessmapTasks = [];

    public TodoTaskPanelWindow(ObservableCollection<TodoTask> tasks, Action<TodoTask, string?> complete, Action<TodoTask, string?> completeWithSolution, Action<TodoTask, string?> skip, Action<TodoTask, string?> showTaskHistory, Action<TodoTask, string?> edit, Action<TodoTask, string?> duplicate,
        Action<TodoTask, string?> delete, Action<TodoTask, string?> reopen, Action<TodoTask, string?> pause, Action<TodoTask, string?> unpause, Action<TodoTask, int, string?> toggleChecklist,
        Func<Task> onCreate, Action showReport, Action<IReadOnlyList<TodoTaskEntry>> undo,
        Func<Task<IReadOnlyList<BusinessmapTaskCard>>> loadBusinessmapTasks, bool businessmapEnabled,
        UserSettings settings, SettingsStore settingsStore)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _desktopTaskApi = new DesktopTaskApiClient(settings, settingsStore);
        _computerFilter.Style = (Style)System.Windows.Application.Current.FindResource("JeyModelComboBoxStyle");
        _historyPeriodFilter.Style = (Style)System.Windows.Application.Current.FindResource("JeyModelComboBoxStyle");
        _includeHistoryToggle.Style = (Style)System.Windows.Application.Current.FindResource("CompactToggleCheckBoxStyle");
        _historyPeriodFilter.ItemsSource = new[] { "7 dias", "15 dias", "30 dias", "60 dias", "90 dias", "Tudo" };
        _historyPeriodFilter.SelectedIndex = 0;
        _computerFilter.ToolTip = "Filtrar tarefas por computador";
        _tasks = tasks; _complete = complete; _completeWithSolution = completeWithSolution; _skip = skip; _showTaskHistory = showTaskHistory; _edit = edit; _duplicate = duplicate; _delete = delete; _reopen = reopen;
        _pause = pause; _unpause = unpause; _toggleChecklist = toggleChecklist; _create = onCreate; _showReport = showReport; _undo = undo;
        _loadBusinessmapTasks = loadBusinessmapTasks; _businessmapEnabled = businessmapEnabled;
        Width = 390; Height = SystemParameters.WorkArea.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Topmost = true; Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        WindowStartupLocation = WindowStartupLocation.Manual; Left = SystemParameters.WorkArea.Right - Width; Top = SystemParameters.WorkArea.Top;
        var root = new DockPanel { Margin = new Thickness(18) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        _title = new TextBlock { Text = "Tarefas", FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        WindowDragBehavior.Attach(this, _title);
        DockPanel.SetDock(_title, Dock.Left); header.Children.Add(_title);
        _businessmapButton = IconButton("\uE71B", "Mostrar tarefas do Businessmap");
        _businessmapButton.Click += async (_, _) => await ToggleBusinessmapAsync();
        DockPanel.SetDock(_businessmapButton, Dock.Right); header.Children.Add(_businessmapButton);
        var collapse = IconButton("\uE76C", "Recolher painel"); collapse.Click += (_, _) => Hide(); DockPanel.SetDock(collapse, Dock.Right); header.Children.Add(collapse);
        _searchButton = IconButton("\uE721", "Pesquisar tarefas");
        _searchButton.Click += (_, _) => ToggleTaskSearch();
        DockPanel.SetDock(_searchButton, Dock.Right); header.Children.Add(_searchButton);
        _historyButton = IconButton("\uE81C", "Ver tarefas concluídas");
        _historyButton.Click += async (_, _) => await ToggleHistoryViewAsync();
        DockPanel.SetDock(_historyButton, Dock.Right); header.Children.Add(_historyButton); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        _reportButton = IconButton("\uE9D2", "Relatório de tarefas"); _reportButton.Click += (_, _) => _showReport(); DockPanel.SetDock(_reportButton, Dock.Right); header.Children.Add(_reportButton);
        var content = new DockPanel();
        _newTaskButton = new Button { Content = "＋  Nova tarefa", Height = 40, Margin = new Thickness(0, 12, 0, 0), Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)), Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)), FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
        _newTaskButton.Click += async (_, _) => await RunUndoableCreateAsync();
        _undoButton = new Button
        {
            Content = "Desfazer", Height = 34, Margin = new Thickness(0, 10, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White,
            BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Desfaz a última ação no painel de tarefas", Visibility = Visibility.Collapsed
        };
        _undoButton.Click += (_, _) => UndoLastAction();
        _undoTimer.Tick += (_, _) => ClearUndo();
        _remoteRefreshTimer.Tick += async (_, _) => await RefreshRemoteTasksAsync();
        var bottomActions = new StackPanel();
        bottomActions.Children.Add(_undoButton);
        bottomActions.Children.Add(_newTaskButton);
        DockPanel.SetDock(bottomActions, Dock.Bottom); content.Children.Add(bottomActions);
        var filterRow = new StackPanel();
        var computerFilterRow = new DockPanel();
        _refreshRemoteButton.Click += async (_, _) => await RefreshRemoteTasksAsync();
        DockPanel.SetDock(_refreshRemoteButton, Dock.Right); computerFilterRow.Children.Add(_refreshRemoteButton);
        _computerFilter.SelectionChanged += (_, _) =>
        {
            if (_computerFilter.SelectedItem is ComboBoxItem option && option.Tag is string id)
            {
                _selectedComputerId = id;
                Refresh();
            }
        };
        computerFilterRow.Children.Add(_computerFilter);
        filterRow.Children.Add(computerFilterRow);
        _tagFilterContainer.Children.Add(new ScrollViewer
        {
            MaxHeight = 58, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _tagFilterOptions
        });
        filterRow.Children.Add(_tagFilterContainer);
        _historySearchBox.Padding = new Thickness(9, 5, 9, 5);
        _historySearchBox.FontSize = 12;
        _historySearchBox.Foreground = Brushes.White;
        _historySearchBox.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48));
        _historySearchBox.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        _taskSearchBox.Foreground = Brushes.White;
        _taskSearchBox.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48));
        _taskSearchBox.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        _taskSearchBox.TextChanged += (_, _) => { _taskSearchDebounce.Stop(); _taskSearchDebounce.Start(); };
        _taskSearchDebounce.Tick += (_, _) => { _taskSearchDebounce.Stop(); Refresh(); };
        _includeHistoryToggle.Checked += async (_, _) => await SetSearchIncludesHistoryAsync(true);
        _includeHistoryToggle.Unchecked += async (_, _) => await SetSearchIncludesHistoryAsync(false);
        var taskSearchRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_includeHistoryToggle, Dock.Right);
        taskSearchRow.Children.Add(_includeHistoryToggle);
        taskSearchRow.Children.Add(_taskSearchBox);
        _taskSearchPanel.Children.Add(taskSearchRow);
        filterRow.Children.Add(_taskSearchPanel);
        filterRow.Children.Add(_historySearchLabel);
        _historySearchDebounce.Tick += (_, _) => { _historySearchDebounce.Stop(); Refresh(); };
        _historySearchBox.TextChanged += (_, _) => { _historySearchDebounce.Stop(); _historySearchDebounce.Start(); };
        _historyPeriodFilter.SelectionChanged += (_, _) => Refresh();
        var historySearchRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_historyPeriodFilter, Dock.Right);
        historySearchRow.Children.Add(_historyPeriodFilter);
        _historySearchBox.Margin = new Thickness(0, 0, 0, 8);
        historySearchRow.Children.Add(_historySearchBox);
        filterRow.Children.Add(historySearchRow);
        DockPanel.SetDock(filterRow, Dock.Top); content.Children.Add(filterRow);
        _taskScrollViewer.Content = _list;
        content.Children.Add(_taskScrollViewer); root.Children.Add(content);
        Content = root; UpdateComputerFilter(); Refresh();
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible) { ClearUndo(); _remoteRefreshTimer.Stop(); }
            else { _remoteRefreshTimer.Start(); await RefreshRemoteTasksAsync(); }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape || (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Left)) { e.Handled = true; Hide(); } };
        Deactivated += (_, _) => { if (!_modalChildActive) Hide(); };
    }

    public IReadOnlyList<TodoTask> GetTasksForLink(string? peerId)
        => peerId is null ? _tasks.ToArray() : _remoteTasks.Where(item => item.PeerId == peerId).Select(item => item.Task).ToArray();

    public void Refresh()
    {
        if (_showBusinessmap)
        {
            RenderBusinessmapTasks();
            return;
        }
        TryPromotePendingUndo();
        _list.Children.Clear();
        _taskCards.Clear();
        _title.Text = _searchOpen ? "Pesquisar" : _showHistory ? "Histórico" : "Tarefas";
        var historyDays = _historyPeriodFilter.SelectedIndex switch
        {
            1 => 15, 2 => 30, 3 => 60, 4 => 90, 5 => (int?)null, _ => 7
        };
        var historyCutoff = historyDays is { } days ? DateTimeOffset.UtcNow.AddDays(-days) : (DateTimeOffset?)null;
        bool IsInHistoryPeriod(DateTimeOffset? completedAt)
            => completedAt is { } completed && (historyCutoff is null || completed >= historyCutoff.Value);
        var localTasks = _tasks.Where(task => _searchOpen
                ? task.CompletedAt is null || (_searchIncludesHistory && task.CompletedAt is not null)
                : _showHistory ? IsInHistoryPeriod(task.CompletedAt) : task.CompletedAt is null && task.CreatedAt <= DateTimeOffset.Now)
            .Where(task => !_searchOpen || task.CompletedAt is not null || task.CreatedAt <= DateTimeOffset.Now)
            .Select(task => new RemoteTodoTask(task, Environment.MachineName, false, string.Empty));
        var remoteTasks = _remoteTasks.Where(item => _searchOpen
            ? item.Task.CompletedAt is null || (_searchIncludesHistory && item.Task.CompletedAt is not null)
            : _showHistory ? IsInHistoryPeriod(item.Task.CompletedAt) : item.Task.CompletedAt is null && item.Task.CreatedAt <= DateTimeOffset.Now)
            .Where(item => !_searchOpen || item.Task.CompletedAt is not null || item.Task.CreatedAt <= DateTimeOffset.Now);
        UpdateTagFilterOptions(localTasks.Concat(remoteTasks).SelectMany(item => item.Task.Tags).Distinct(StringComparer.OrdinalIgnoreCase));
        var entries = _selectedComputerId switch
        {
            AllComputersFilter => localTasks.Concat(remoteTasks).ToList(),
            LocalComputerFilter => localTasks.ToList(),
            _ => remoteTasks.Where(item => item.PeerId == _selectedComputerId).ToList()
        };
        if (_selectedTagFilters.Count > 0)
            entries = entries.Where(item => _selectedTagFilters.All(selectedTag => item.Task.Tags.Contains(selectedTag, StringComparer.OrdinalIgnoreCase))).ToList();
        _historySearchBox.Visibility = _showHistory ? Visibility.Visible : Visibility.Collapsed;
        _historySearchLabel.Visibility = _showHistory ? Visibility.Visible : Visibility.Collapsed;
        _historyPeriodFilter.Visibility = _showHistory ? Visibility.Visible : Visibility.Collapsed;
        _taskSearchPanel.Visibility = _searchOpen ? Visibility.Visible : Visibility.Collapsed;
        _taskSearchBox.Visibility = _searchOpen ? Visibility.Visible : Visibility.Collapsed;
        _includeHistoryToggle.Visibility = _searchOpen ? Visibility.Visible : Visibility.Collapsed;
        _searchButton.ToolTip = _searchOpen ? "Fechar pesquisa" : "Pesquisar tarefas";
        var search = _searchOpen ? _taskSearchBox.Text.Trim() : _historySearchBox.Text.Trim();
        if (search.Length > 0 && (_searchOpen || _showHistory))
            entries = entries.Where(item => MatchesTaskSearch(item.Task, search)).ToList();
        if (_loadingRemoteTasks && _selectedComputerId != LocalComputerFilter)
            _list.Children.Add(new TextBlock { Text = "Consultando computadores pareados…", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        if (!string.IsNullOrWhiteSpace(_remoteTaskError) && _selectedComputerId != LocalComputerFilter)
            _list.Children.Add(new TextBlock { Text = _remoteTaskError, Foreground = new SolidColorBrush(Color.FromRgb(255, 190, 120)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        foreach (var dayGroup in entries.GroupBy(item => (item.Task.CompletedAt ?? item.Task.CreatedAt).ToLocalTime().Date).OrderByDescending(group => group.Key))
        {
            var day = dayGroup.Key;
            var dayLabel = day == DateTime.Today ? "Hoje" : day == DateTime.Today.AddDays(-1) ? "Ontem" : day.ToString("dddd, dd/MM/yyyy", System.Globalization.CultureInfo.CurrentCulture);
            _list.Children.Add(new TextBlock { Text = dayLabel, Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 7) });
            foreach (var item in dayGroup.OrderBy(item => item.Task.CompletedAt ?? item.Task.CreatedAt))
            {
            var task = item.Task;
            var isHistoryItem = task.CompletedAt is not null;
            var card = new Border { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), CornerRadius = new CornerRadius(9), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 9) };
            _taskCards[(task.Id, item.PeerId)] = card;
            var layout = new StackPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 4) };
            var peerId = item.IsRemote ? item.PeerId : null;
            if (!isHistoryItem)
            {
                if (_settings.AllowTodoTaskSolutionDescription)
                {
                    var completionButton = IconButton("", "Concluir");
                    var completionMenu = new StackPanel();
                    var completionMenuBorder = new Border
                    {
                        Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(67, 72, 84)),
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                        Padding = new Thickness(4), Child = completionMenu
                    };
                    var completionPopup = new System.Windows.Controls.Primitives.Popup
                    {
                        PlacementTarget = completionButton,
                        Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                        HorizontalOffset = -172, VerticalOffset = 3,
                        StaysOpen = true, AllowsTransparency = true, Child = completionMenuBorder
                    };
                    var closeCompletionPopupTimer = new System.Windows.Threading.DispatcherTimer
                    {
                        Interval = TimeSpan.FromMilliseconds(160)
                    };
                    closeCompletionPopupTimer.Tick += (_, _) =>
                    {
                        closeCompletionPopupTimer.Stop();
                        if (!completionButton.IsMouseOver && !completionMenuBorder.IsMouseOver)
                            completionPopup.IsOpen = false;
                    };
                    completionButton.MouseEnter += (_, _) =>
                    {
                        closeCompletionPopupTimer.Stop();
                        completionPopup.IsOpen = true;
                    };
                    completionButton.MouseLeave += (_, _) => closeCompletionPopupTimer.Start();
                    completionMenuBorder.MouseEnter += (_, _) => closeCompletionPopupTimer.Stop();
                    completionMenuBorder.MouseLeave += (_, _) => closeCompletionPopupTimer.Start();

                    void RememberCompletionChoice(bool withSolution)
                    {
                        if (_settings.LastTodoTaskCompletionUsedSolution == withSolution) return;
                        _settings.LastTodoTaskCompletionUsedSolution = withSolution;
                        try { _settingsStore.Save(_settings); }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        { CriticalErrorLog.Write("Salvar preferência de conclusão de tarefas", exception); }
                        UpdateCompletionButton();
                    }

                    void UpdateCompletionButton()
                    {
                        var withSolution = _settings.LastTodoTaskCompletionUsedSolution;
                        completionButton.Content = CreateTaskCompletionGlyph(withSolution);
                        completionButton.ToolTip = withSolution
                            ? "Concluir e registrar solução · passe o mouse para escolher"
                            : "Concluir · passe o mouse para escolher entre as opções";
                    }

                    void RunCompletionChoice(bool withSolution)
                    {
                        completionPopup.IsOpen = false;
                        RunUndoableAction(() =>
                        {
                            if (withSolution) _completeWithSolution(task, peerId);
                            else _complete(task, peerId);
                            RememberCompletionChoice(withSolution);
                        });
                    }

                    Button CreateCompletionMenuOption(string label, bool withSolution)
                    {
                        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                        content.Children.Add(CreateTaskCompletionGlyph(withSolution, 19));
                        content.Children.Add(new TextBlock
                        {
                            Text = label, FontFamily = new FontFamily("Segoe UI"), Foreground = Brushes.White, FontSize = 12,
                            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 4, 0)
                        });
                        var option = new Button
                        {
                            Content = content, FontFamily = new FontFamily("Segoe UI"), Height = 32, MinWidth = 248,
                            HorizontalContentAlignment = HorizontalAlignment.Left,
                            Background = new SolidColorBrush(Color.FromRgb(44, 48, 58)),
                            Foreground = Brushes.White, BorderThickness = new Thickness(0),
                            Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 1, 0, 1),
                            Cursor = System.Windows.Input.Cursors.Hand
                        };
                        option.Click += (_, _) => RunCompletionChoice(withSolution);
                        return option;
                    }

                    completionMenu.Children.Add(CreateCompletionMenuOption("Concluir", withSolution: false));
                    completionMenu.Children.Add(CreateCompletionMenuOption("Concluir e preencher a solução", withSolution: true));
                    completionButton.Click += (_, _) => RunCompletionChoice(_settings.LastTodoTaskCompletionUsedSolution);
                    UpdateCompletionButton();
                    actions.Children.Add(completionButton);
                }
                else
                {
                    var done = IconButton("\uE73E", "Concluir"); done.Click += (_, _) => RunUndoableAction(() => _complete(task, peerId));
                    actions.Children.Add(done);
                }
                if (task.IsRecurring)
                {
                    var skip = IconButton("\uE8F8", "Pular esta ocorrência recorrente");
                    skip.Click += (_, _) => RunUndoableAction(() => _skip(task, peerId));
                    actions.Children.Add(skip);
                }
                if (task.PausedAt is null)
                {
                    var pause = IconButton("", "Pausar tarefa");
                    var pauseGlyph = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    pauseGlyph.Children.Add(new System.Windows.Shapes.Rectangle { Width = 3, Height = 14, Fill = Brushes.White, Margin = new Thickness(1, 0, 1, 0) });
                    pauseGlyph.Children.Add(new System.Windows.Shapes.Rectangle { Width = 3, Height = 14, Fill = Brushes.White, Margin = new Thickness(1, 0, 1, 0) });
                    pause.Content = pauseGlyph;
                    pause.Click += (_, _) => RunUndoableAction(() => _pause(task, peerId));
                    actions.Children.Add(pause);
                }
                else
                {
                    var unpause = IconButton("\uE768", "Destravar tarefa"); unpause.Click += (_, _) => RunUndoableAction(() => _unpause(task, peerId));
                    actions.Children.Add(unpause);
                }
            }
            else
            {
                var reopen = IconButton("\uE777", "Reabrir tarefa"); reopen.Click += (_, _) => RunUndoableAction(() => _reopen(task, peerId)); actions.Children.Add(reopen);
            }
            var options = new Button
            {
                Content = "···", Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(3, 0, 0, 0),
                Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White,
                BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand,
                FontSize = 18, ToolTip = "Mais opções"
            };
            var optionsMenu = new System.Windows.Controls.ContextMenu
            {
                Background = new SolidColorBrush(Color.FromRgb(37, 40, 48)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(68, 72, 82)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                PlacementTarget = options
            };
            optionsMenu.Resources[System.Windows.SystemColors.HighlightBrushKey] = new SolidColorBrush(Color.FromRgb(55, 60, 71));
            optionsMenu.Resources[System.Windows.SystemColors.HighlightTextBrushKey] = Brushes.White;
            System.Windows.Controls.MenuItem CreateTaskOption(string label, string glyph, Action action, bool destructive = false)
            {
                var iconColor = destructive
                    ? new SolidColorBrush(Color.FromRgb(255, 133, 133))
                    : new SolidColorBrush(Color.FromRgb(180, 243, 106));
                var option = new System.Windows.Controls.MenuItem
                {
                    Header = label,
                    Icon = new TextBlock
                    {
                        Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14,
                        Foreground = iconColor, Width = 20, VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    Foreground = destructive ? iconColor : Brushes.White,
                    Background = new SolidColorBrush(Color.FromRgb(37, 40, 48)),
                    Padding = new Thickness(10, 7, 18, 7), FontSize = 12, MinWidth = 210
                };
                option.Click += (_, _) => action();
                return option;
            }
            optionsMenu.Items.Add(CreateTaskOption("Editar", "\uE70F", () => RunUndoableAction(() => _edit(task, peerId))));
            optionsMenu.Items.Add(CreateTaskOption("Duplicar", "\uE8C8", () => RunUndoableAction(() => _duplicate(task, peerId))));
            optionsMenu.Items.Add(CreateTaskOption("Histórico desta tarefa", "\uE81C", () => _showTaskHistory(task, peerId)));
            optionsMenu.Items.Add(new System.Windows.Controls.Separator());
            optionsMenu.Items.Add(CreateTaskOption("Excluir", "\uE74D", () => RunUndoableAction(() => _delete(task, peerId)), destructive: true));
            options.Click += (_, _) => optionsMenu.IsOpen = true;
            options.ContextMenu = optionsMenu;
            actions.Children.Add(options);
            layout.Children.Add(actions);
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = TodoTaskDisplay.Reference(task), Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 10, Margin = new Thickness(0, 0, 0, 3) });
            var taskBadges = new WrapPanel { Margin = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            taskBadges.Children.Add(new Border { Background = item.IsRemote ? new SolidColorBrush(Color.FromRgb(75, 65, 105)) : new SolidColorBrush(Color.FromRgb(53, 70, 48)), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 5, 3), Child = new TextBlock { Text = item.ComputerName, Foreground = Brushes.White, FontSize = 9 }, ToolTip = item.IsRemote ? $"Tarefa do computador {item.ComputerName}" : "Tarefa deste computador" });
            foreach (var tag in task.Tags)
            {
                var color = TodoTaskTagPalette.ColorFor(tag);
                taskBadges.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(45, color.R, color.G, color.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(0, 0, 5, 3), Child = new TextBlock { Text = tag, Foreground = new SolidColorBrush(color), FontSize = 9 }, ToolTip = tag });
            }
            body.Children.Add(taskBadges);
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new Border { Width = 10, Height = 10, Background = TodoTaskEditWindow.CategoryBrush(task.CategoryColor), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 7, 0), ToolTip = $"Prioridade {task.CategoryColor}" });
            if (task.IsRecurring)
            {
                var recurrenceIcon = new TextBlock { Text = "\uE895", FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = new SolidColorBrush(Color.FromRgb(137, 207, 255)), FontSize = 12, Margin = new Thickness(0, 2, 6, 0), ToolTip = "Tarefa recorrente" };
                System.Windows.Automation.AutomationProperties.SetName(recurrenceIcon, "Tarefa recorrente");
                titleRow.Children.Add(recurrenceIcon);
            }
            var selectableTitle = CreateSelectableTaskText(task.Title, Brushes.White, 14, FontWeights.SemiBold);
            selectableTitle.MaxWidth = 280;
            titleRow.Children.Add(selectableTitle);
            body.Children.Add(titleRow);
            if (task.Checklist.Count > 0)
            {
                var progress = TodoTaskChecklistWeightPolicy.CompletedPercent(task.Checklist);
                var progressRow = new DockPanel { Margin = new Thickness(0, 7, 0, 4) };
                var percent = new TextBlock { Text = $"{progress:0.#}%", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(percent, Dock.Right); progressRow.Children.Add(percent);
                var bar = new System.Windows.Controls.ProgressBar { Minimum = 0, Maximum = 100, Value = (double)progress, Height = 6, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), Background = new SolidColorBrush(Color.FromRgb(58, 62, 72)) };
                progressRow.Children.Add(bar); body.Children.Add(progressRow);
                for (var index = 0; index < task.Checklist.Count; index++)
                {
                    var entry = task.Checklist[index];
                    var checklistRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                    var check = new System.Windows.Controls.CheckBox
                    {
                        IsChecked = entry.IsCompleted,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(0, 1, 5, 0)
                    };
                    var checklistText = CreateSelectableTaskText($"{entry.Title} ({entry.Weight:0.#}%)",
                        new SolidColorBrush(Color.FromRgb(190, 194, 204)), 11, FontWeights.Normal);
                    checklistText.MaxWidth = 240;
                    var itemIndex = index;
                    check.Click += (_, _) => RunUndoableAction(() => _toggleChecklist(task, itemIndex, peerId));
                    checklistRow.Children.Add(check);
                    checklistRow.Children.Add(checklistText);
                    body.Children.Add(checklistRow);
                }
            }
            if (!string.IsNullOrWhiteSpace(task.Description))
            {
                var description = CreateSelectableTaskText(task.Description, new SolidColorBrush(Color.FromRgb(190, 194, 204)), 12);
                description.MaxHeight = 130;
                description.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                description.Margin = new Thickness(0, 5, 0, 5);
                body.Children.Add(description);
            }
            var statusLabel = task.SkippedAt is not null ? $" · Pulada {task.SkippedAt.Value.LocalDateTime:g}"
                : task.CompletedAt is null ? string.Empty : $" · Concluída {task.CompletedAt.Value.LocalDateTime:g}";
            body.Children.Add(new TextBlock { Text = $"Criada {task.CreatedAt.LocalDateTime:g}{statusLabel}" + (task.PausedAt is null ? "" : $" · Pausada {task.PausedAt.Value.LocalDateTime:g}"), Foreground = new SolidColorBrush(Color.FromRgb(135, 140, 151)), FontSize = 10 });
            if (isHistoryItem && !string.IsNullOrWhiteSpace(task.SolutionDescription))
            {
                var solution = CreateSelectableTaskText($"Solução: {task.SolutionDescription}", new SolidColorBrush(Color.FromRgb(190, 194, 204)), 11);
                solution.Margin = new Thickness(0, 5, 0, 0);
                body.Children.Add(solution);
            }
            if (task.PausedAt is not null && (!string.IsNullOrWhiteSpace(task.PausedBy) || !string.IsNullOrWhiteSpace(task.PauseReason)))
                body.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { string.IsNullOrWhiteSpace(task.PausedBy) ? null : $"Responsável: {task.PausedBy}", string.IsNullOrWhiteSpace(task.PauseReason) ? null : $"Motivo: {task.PauseReason}" }.Where(value => value is not null)), Foreground = new SolidColorBrush(Color.FromRgb(255, 204, 0)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            if (task.ReminderIntervalMinutes is not null || task.ScheduledReminderAt is not null)
                body.Children.Add(new TextBlock { Text = TodoTaskDisplay.ReminderLabel(task), Foreground = task.IsCriticalReminder ? new SolidColorBrush(Color.FromRgb(255, 190, 120)) : new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 10, Margin = new Thickness(0, 3, 0, 0) });
            var resourceLinks = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            foreach (var url in task.Urls.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var label = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.Host : "URL";
                resourceLinks.Children.Add(ResourceLinkButton($"↗ {label}", url));
            }
            foreach (var path in task.Attachments.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (item.IsRemote)
                    resourceLinks.Children.Add(new TextBlock { Text = $"📎 {System.IO.Path.GetFileName(path)}", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 10, Margin = new Thickness(0, 0, 10, 2), ToolTip = $"Anexo no computador {item.ComputerName}" });
                else resourceLinks.Children.Add(ResourceLinkButton($"📎 {System.IO.Path.GetFileName(path)}", path));
            }
            foreach (var linkedId in task.LinkedTaskIds)
            {
                var linkedTask = item.IsRemote
                    ? entries.FirstOrDefault(candidate => candidate.Task.Id == linkedId && candidate.PeerId == item.PeerId)?.Task
                    : _tasks.FirstOrDefault(candidate => candidate.Id == linkedId);
                if (linkedTask is null) continue;
                resourceLinks.Children.Add(TaskLinkButton($"↔ {TodoTaskDisplay.Reference(linkedTask)} {linkedTask.Title}", () => NavigateToTask(linkedId, item.IsRemote ? item.PeerId : null)));
            }
            if (resourceLinks.Children.Count > 0) body.Children.Add(resourceLinks);
            layout.Children.Add(body); card.Child = layout; _list.Children.Add(card);
            }
        }
        if (entries.Count == 0 && !_loadingRemoteTasks) _list.Children.Add(new TextBlock { Text = _searchOpen ? "Nenhuma tarefa encontrada." : _showHistory ? "Nenhuma tarefa concluída." : "Nenhuma tarefa em aberto.", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 13, Margin = new Thickness(0, 10, 0, 0) });
    }

    private void ToggleTaskSearch()
    {
        _searchOpen = !_searchOpen;
        if (_searchOpen)
        {
            _showHistory = false;
            _taskSearchBox.Text = string.Empty;
            _includeHistoryToggle.IsChecked = _searchIncludesHistory = false;
            Refresh();
            _taskSearchBox.Focus();
            System.Windows.Input.Keyboard.Focus(_taskSearchBox);
            _ = RefreshRemoteTasksAsync();
            return;
        }

        _taskSearchBox.Text = string.Empty;
        _searchIncludesHistory = false;
        _includeHistoryToggle.IsChecked = false;
        Refresh();
    }

    private void NavigateToTask(string taskId, string? peerId)
    {
        var target = peerId is null
            ? _tasks.FirstOrDefault(candidate => candidate.Id == taskId)
            : _remoteTasks.FirstOrDefault(candidate => candidate.PeerId == peerId && candidate.Task.Id == taskId)?.Task;
        if (target is null) return;

        _selectedComputerId = peerId ?? LocalComputerFilter;
        _showHistory = target.CompletedAt is not null;
        _searchOpen = false;
        _searchIncludesHistory = false;
        _taskSearchBox.Clear();
        _historySearchBox.Clear();
        _selectedTagFilters.Clear();
        UpdateComputerFilter();
        Refresh();

        var key = (taskId, peerId ?? string.Empty);
        if (!_taskCards.TryGetValue(key, out var card)) return;
        card.BringIntoView();
        card.BorderBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106));
        card.BorderThickness = new Thickness(2);
        var highlightTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        highlightTimer.Tick += (_, _) =>
        {
            highlightTimer.Stop();
            card.BorderThickness = new Thickness(0);
        };
        highlightTimer.Start();
    }

    private async Task ToggleHistoryViewAsync()
    {
        _searchOpen = false;
        _taskSearchBox.Text = string.Empty;
        _searchIncludesHistory = false;
        _includeHistoryToggle.IsChecked = false;
        _showHistory = !_showHistory;
        _historyButton.ToolTip = _showHistory ? "Ver tarefas em aberto" : "Ver tarefas concluídas";
        Refresh();
        await RefreshRemoteTasksAsync();
    }

    private async Task SetSearchIncludesHistoryAsync(bool includeHistory)
    {
        if (_searchIncludesHistory == includeHistory) return;
        _searchIncludesHistory = includeHistory;
        Refresh();
        await RefreshRemoteTasksAsync();
    }

    private static bool MatchesTaskSearch(TodoTask task, string search)
    {
        static bool Contains(string? value, string query)
            => !string.IsNullOrEmpty(value) && value.Contains(query, StringComparison.CurrentCultureIgnoreCase);

        return Contains(task.Title, search)
            || Contains(task.Description, search)
            || task.Tags.Any(tag => Contains(tag, search))
            || task.Checklist.Any(item => Contains(item.Title, search))
            || Contains(task.Urls, search)
            || task.Attachments.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(path => Contains(path, search) || Contains(System.IO.Path.GetFileName(path), search));
    }

    private void UpdateTagFilterOptions(IEnumerable<string> tags)
    {
        var availableTags = tags.Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var key = string.Join("\u001f", availableTags);
        if (!string.Equals(key, _tagFilterOptionsKey, StringComparison.Ordinal))
        {
            _tagFilterOptionsKey = key;
            _selectedTagFilters.RemoveWhere(selected => !availableTags.Contains(selected, StringComparer.OrdinalIgnoreCase));
        }
        _tagFilterContainer.Visibility = availableTags.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RenderTagFilterOptions(availableTags);
    }

    private void RenderTagFilterOptions(IEnumerable<string> tags)
    {
        _tagFilterOptions.Children.Clear();
        foreach (var tag in tags)
        {
            var color = TodoTaskTagPalette.ColorFor(tag);
            var selected = _selectedTagFilters.Contains(tag);
            var option = new Button
            {
                Content = tag, Foreground = Brushes.Black, FontSize = 10,
                Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 5),
                Background = new SolidColorBrush(selected
                    ? Color.FromRgb((byte)Math.Min(255, color.R + 28), (byte)Math.Min(255, color.G + 28), (byte)Math.Min(255, color.B + 28))
                    : Color.FromArgb(190, color.R, color.G, color.B)),
                BorderBrush = new SolidColorBrush(selected ? Color.FromRgb(255, 255, 255) : Color.FromArgb(210, color.R, color.G, color.B)),
                BorderThickness = new Thickness(selected ? 2 : 1),
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
                ToolTip = $"Filtrar tarefas pela tag {tag}"
            };
            option.Click += (_, _) =>
            {
                if (!_selectedTagFilters.Add(tag)) _selectedTagFilters.Remove(tag);
                Refresh();
                RenderTagFilterOptions(tags);
            };
            _tagFilterOptions.Children.Add(new Border
            {
                Child = option, CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 6, 5), ClipToBounds = true
            });
        }
    }

    public IReadOnlyList<DesktopPairedPeer> OnlineDesktopPeers => _onlinePeers.ToArray();

    public async Task RefreshRemoteTasksAsync()
    {
        if (_loadingRemoteTasks)
        {
            _remoteRefreshQueued = true;
            return;
        }
        if (_settings.DesktopPeers.Count == 0) return;
        _loadingRemoteTasks = true;
        _remoteTaskError = null;
        Refresh();
        try
        {
            var statuses = _searchOpen && _searchIncludesHistory
                ? new[] { "open", "completed" }
                : new[] { _showHistory ? "completed" : "open" };
            var results = await Task.WhenAll(_settings.DesktopPeers.Select(async peer =>
            {
                try
                {
                    var taskSets = await Task.WhenAll(statuses.Select(status => _desktopTaskApi.GetTasksAsync(peer, status)));
                    var tasks = taskSets.SelectMany(taskSet => taskSet).DistinctBy(task => task.Id).ToArray();
                    return (Peer: peer, Tasks: (IReadOnlyList<TodoTaskEntry>)tasks, Error: (string?)null);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or CryptographicException or System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException or InvalidOperationException)
                { return (Peer: peer, Tasks: (IReadOnlyList<TodoTaskEntry>)[], Error: $"{peer.Name}: {exception.Message}"); }
            }));
            _onlinePeers.Clear();
            _onlinePeers.AddRange(results.Where(result => result.Error is null).Select(result => result.Peer));
            _remoteTasks.Clear();
            foreach (var result in results.Where(result => result.Error is null))
                _remoteTasks.AddRange(result.Tasks.Select(task => new RemoteTodoTask(FromRemoteEntry(task), result.Peer.Name, true, result.Peer.Id)));
            _remoteTaskError = string.Join(" · ", results.Where(result => result.Error is not null).Select(result => result.Error!));
            UpdateComputerFilter();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or CryptographicException or System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException)
        {
            _remoteTaskError = exception.Message;
            _onlinePeers.Clear();
            _remoteTasks.Clear();
            UpdateComputerFilter();
        }
        finally
        {
            _loadingRemoteTasks = false;
            Refresh();
            if (_remoteRefreshQueued)
            {
                _remoteRefreshQueued = false;
                _ = RefreshRemoteTasksAsync();
            }
        }
    }

    private void UpdateComputerFilter()
    {
        var previous = _selectedComputerId;
        _computerFilter.Items.Clear();
        _computerFilter.Items.Add(CreateComputerFilterItem("Este computador", LocalComputerFilter, TodoTaskComputerPalette.Local, "Este computador"));
        foreach (var peer in _onlinePeers.OrderBy(peer => peer.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var peerIndex = Math.Max(0, _settings.DesktopPeers.FindIndex(candidate => candidate.Id == peer.Id));
            _computerFilter.Items.Add(CreateComputerFilterItem(peer.Name, peer.Id, TodoTaskComputerPalette.Remote(peerIndex), "Computador pareado"));
        }
        if (_onlinePeers.Count > 0)
            _computerFilter.Items.Add(new ComboBoxItem
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = "▦", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 14, Margin = new Thickness(0, 0, 8, 0) },
                        new TextBlock { Text = "Todos os computadores", VerticalAlignment = VerticalAlignment.Center }
                    }
                },
                Tag = AllComputersFilter
            });
        var selected = _computerFilter.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, previous));
        if (selected is null) { _selectedComputerId = LocalComputerFilter; selected = (ComboBoxItem)_computerFilter.Items[0]; }
        _computerFilter.SelectedItem = selected;
        _computerFilter.Visibility = _onlinePeers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _refreshRemoteButton.Visibility = _onlinePeers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ComboBoxItem CreateComputerFilterItem(string name, string id, Color color, string description)
        => new()
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(color), Margin = new Thickness(0, 0, 8, 0) },
                    new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            },
            Tag = id,
            ToolTip = description
        };

    private static TodoTask FromRemoteEntry(TodoTaskEntry task)
        => new() { Id = task.Id, Title = task.Title, Description = task.Description, CreatedAt = task.CreatedAt, CompletedAt = task.CompletedAt,
            TaskNumber = task.TaskNumber, ReminderIntervalMinutes = task.ReminderIntervalMinutes, CategoryColor = task.CategoryColor,
            LastReminderAt = task.LastReminderAt, ScheduledReminderAt = task.ScheduledReminderAt, IsCriticalReminder = task.IsCriticalReminder,
            ScheduledReminderSentAt = task.ScheduledReminderSentAt, Urls = task.Urls, Attachments = task.Attachments, PausedAt = task.PausedAt,
            PauseReason = task.PauseReason, PausedBy = task.PausedBy, Checklist = task.Checklist ?? [], Tags = task.Tags ?? [], SolutionDescription = task.SolutionDescription,
            LinkedTaskIds = task.LinkedTaskIds ?? [], IsRecurring = task.IsRecurring, RecurrenceInterval = task.RecurrenceInterval,
            RecurrenceUnit = task.RecurrenceUnit, RecurrenceWeekdays = task.RecurrenceWeekdays ?? [], RecurrenceEndDate = task.RecurrenceEndDate,
            RecurrenceSeriesId = task.RecurrenceSeriesId, SkippedAt = task.SkippedAt };

    private sealed record RemoteTodoTask(TodoTask Task, string ComputerName, bool IsRemote, string PeerId);

    public void SetBusinessmapEnabled(bool enabled)
    {
        _businessmapEnabled = enabled;
        _businessmapButton.ToolTip = enabled ? "Mostrar tarefas do Businessmap" : "Configure a integração do Businessmap";
    }

    private async Task ToggleBusinessmapAsync()
    {
        if (!_showBusinessmap && !_businessmapEnabled)
        {
            MessageBox.Show("Configure e ative a sincronização do Businessmap em … > Configurações de tarefas.", "Tarefas do Businessmap", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _showBusinessmap = !_showBusinessmap;
        _showHistory = false;
        _searchOpen = false;
        _taskSearchBox.Text = string.Empty;
        _searchIncludesHistory = false;
        _includeHistoryToggle.IsChecked = false;
        _searchButton.Visibility = _showBusinessmap ? Visibility.Collapsed : Visibility.Visible;
        _historyButton.Visibility = _showBusinessmap ? Visibility.Collapsed : Visibility.Visible;
        _reportButton.Visibility = _showBusinessmap ? Visibility.Collapsed : Visibility.Visible;
        _newTaskButton.Visibility = _showBusinessmap ? Visibility.Collapsed : Visibility.Visible;
        _undoButton.Visibility = Visibility.Collapsed;
        _businessmapButton.ToolTip = _showBusinessmap ? "Voltar às tarefas do JMD" : "Mostrar tarefas do Businessmap";
        if (_showBusinessmap) await ReloadBusinessmapAsync();
        else Refresh();
    }

    private async Task ReloadBusinessmapAsync()
    {
        if (_loadingBusinessmap) return;
        _loadingBusinessmap = true;
        _businessmapError = null;
        _businessmapTasks = [];
        Refresh();
        try { _businessmapTasks = (await _loadBusinessmapTasks()).ToList(); }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException or ArgumentException or JsonException or CryptographicException)
        { _businessmapError = exception.Message; }
        finally { _loadingBusinessmap = false; Refresh(); }
    }

    private void RenderBusinessmapTasks()
    {
        _list.Children.Clear();
        _title.Text = "Businessmap";
        var refresh = new Button { Content = "Atualizar cartões", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 0, 10), Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        refresh.Click += async (_, _) => await ReloadBusinessmapAsync();
        _list.Children.Add(refresh);
        if (_loadingBusinessmap)
        {
            _list.Children.Add(new TextBlock { Text = "Carregando cartões…", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 12 });
            return;
        }
        if (_businessmapError is not null)
        {
            _list.Children.Add(new TextBlock { Text = _businessmapError, Foreground = new SolidColorBrush(Color.FromRgb(255, 145, 135)), FontSize = 12, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var task in _businessmapTasks)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = $"{task.BoardName} · {task.LaneName}", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) });
            body.Children.Add(new TextBlock { Text = task.Title, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { task.OwnerName, task.ColumnName, task.Deadline }.Where(value => !string.IsNullOrWhiteSpace(value))), Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            if (!string.IsNullOrWhiteSpace(task.Description)) body.Children.Add(new TextBlock { Text = task.Description, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0), MaxHeight = 100 });
            var card = new Border { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), CornerRadius = new CornerRadius(9), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 9), Child = body, ToolTip = $"Cartão #{task.Id}" };
            _list.Children.Add(card);
        }
        if (_businessmapTasks.Count == 0) _list.Children.Add(new TextBlock { Text = "Nenhum cartão corresponde aos quadros e filtros selecionados.", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
    }

    public void ShowOpenTasks()
    {
        _showHistory = false;
        _searchOpen = false;
        _taskSearchBox.Text = string.Empty;
        _searchIncludesHistory = false;
        _includeHistoryToggle.IsChecked = false;
        _historyButton.ToolTip = "Ver tarefas concluídas";
        Refresh();
    }

    public void SetModalChildActive(bool active)
    {
        _modalChildActive = active;
        if (!active && IsVisible) Activate();
    }

    public void FocusFirstAction()
    {
        var firstAction = _list.Children.OfType<Border>()
            .Select(card => card.Child as StackPanel)
            .Where(layout => layout is not null)
            .SelectMany(layout => layout!.Children.OfType<StackPanel>().Take(1))
            .SelectMany(actions => actions.Children.OfType<Button>())
            .FirstOrDefault();
        if (firstAction is not null) Keyboard.Focus(firstAction);
    }

    private static Button IconButton(string glyph, string hint) => new() { Content = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Width = 28, Height = 28, Margin = new Thickness(1), ToolTip = hint, Focusable = true, Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };

    private static UIElement CreateTaskCompletionGlyph(bool withSolution, double size = 20)
    {
        if (!withSolution)
            return new TextBlock
            {
                Text = "\uE73E", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size * 0.8,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

        var glyph = new Grid { Width = size, Height = size };
        glyph.Children.Add(new TextBlock
        {
            Text = "\uE8FD", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size * 0.8,
            Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        glyph.Children.Add(new Border
        {
            Width = size * 0.55, Height = size * 0.55, CornerRadius = new CornerRadius(size),
            Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = new TextBlock
            {
                Text = "\uE8FB", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size * 0.35,
                Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        });
        return glyph;
    }

    private static TextBox CreateSelectableTaskText(string text, System.Windows.Media.Brush foreground, double fontSize, FontWeight? fontWeight = null)
        => new()
        {
            Text = text,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Foreground = foreground,
            FontSize = fontSize,
            FontWeight = fontWeight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            CaretBrush = foreground
        };

    private static Button ResourceLinkButton(string label, string target)
    {
        var button = new Button
        {
            Content = label,
            ToolTip = target,
            MaxWidth = 220,
            Margin = new Thickness(0, 0, 10, 2),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            FontSize = 10
        };
        button.Click += (_, _) =>
        {
            try
            {
                var isUrl = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
                if (!isUrl && !System.IO.File.Exists(target) && !System.IO.Directory.Exists(target))
                {
                    System.Windows.MessageBox.Show($"O arquivo anexado não foi encontrado:\n{target}", "Anexo indisponível", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
            {
                System.Windows.MessageBox.Show($"Não foi possível abrir o item:\n{exception.Message}", "Não foi possível abrir", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        return button;
    }

    private static Button TaskLinkButton(string label, Action openTask)
    {
        var button = new Button
        {
            Content = label, ToolTip = "Abrir tarefa vinculada", MaxWidth = 240,
            Margin = new Thickness(0, 0, 10, 2), Padding = new Thickness(0),
            Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
            BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, FontSize = 10
        };
        button.Click += (_, _) => openTask();
        return button;
    }

    private void RunUndoableAction(Action action)
    {
        _pendingUndoSnapshot = CaptureTaskSnapshot();
        try
        {
            action();
            TryPromotePendingUndo();
        }
        finally
        {
            if (_pendingUndoSnapshot is { } pending && TaskSnapshotsEqual(pending, CaptureTaskSnapshot()))
                _pendingUndoSnapshot = null;
        }
    }

    private async Task RunUndoableCreateAsync()
    {
        _pendingUndoSnapshot = CaptureTaskSnapshot();
        try
        {
            await _create();
            TryPromotePendingUndo();
        }
        finally
        {
            if (_pendingUndoSnapshot is { } pending && TaskSnapshotsEqual(pending, CaptureTaskSnapshot()))
                _pendingUndoSnapshot = null;
        }
    }

    private void TryPromotePendingUndo()
    {
        if (_pendingUndoSnapshot is not { } pending || TaskSnapshotsEqual(pending, CaptureTaskSnapshot())) return;
        _undoSnapshot = pending;
        _pendingUndoSnapshot = null;
        _undoButton.Visibility = Visibility.Visible;
        _undoTimer.Stop();
        _undoTimer.Start();
    }

    private void UndoLastAction()
    {
        if (_undoSnapshot is not { } snapshot) return;
        _undoTimer.Stop();
        _undoSnapshot = null;
        _pendingUndoSnapshot = null;
        _undoButton.Visibility = Visibility.Collapsed;
        _undo(snapshot);
    }

    private void ClearUndo()
    {
        _undoTimer.Stop();
        _undoSnapshot = null;
        _pendingUndoSnapshot = null;
        _undoButton.Visibility = Visibility.Collapsed;
    }

    private List<TodoTaskEntry> CaptureTaskSnapshot()
        => _tasks.Select(task => new TodoTaskEntry(task.Id, task.Title, task.Description, task.CreatedAt, task.CompletedAt,
            task.TaskNumber, task.ReminderIntervalMinutes, task.CategoryColor, task.LastReminderAt, task.Urls, task.Attachments,
            task.PausedAt, task.PauseReason, task.PausedBy, [.. task.Checklist], [.. task.Tags], task.SolutionDescription,
            task.ScheduledReminderAt, task.IsCriticalReminder, task.ScheduledReminderSentAt, [.. task.LinkedTaskIds],
            task.IsRecurring, task.RecurrenceInterval, task.RecurrenceUnit, [.. task.RecurrenceWeekdays], task.RecurrenceEndDate,
            task.RecurringReminderTime, [.. task.RecurringReminderWeekdays], task.RecurrenceSeriesId, task.SkippedAt)).ToList();

    private static bool TaskSnapshotsEqual(IReadOnlyList<TodoTaskEntry> left, IReadOnlyList<TodoTaskEntry> right)
        => left.Count == right.Count && left.Zip(right).All(pair =>
            (pair.First with { Checklist = null, LinkedTaskIds = null }) == (pair.Second with { Checklist = null, LinkedTaskIds = null }) &&
            (pair.First.Checklist ?? []).SequenceEqual(pair.Second.Checklist ?? []) &&
            (pair.First.LinkedTaskIds ?? []).SequenceEqual(pair.Second.LinkedTaskIds ?? [], StringComparer.Ordinal));
}
