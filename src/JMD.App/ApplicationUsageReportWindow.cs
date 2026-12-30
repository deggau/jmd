using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JMD.Core;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Cursors = System.Windows.Input.Cursors;

namespace JMD.App;

internal sealed class ApplicationUsageReportWindow : Window
{
    private static readonly Dictionary<string, ImageSource?> SoftwareIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object SoftwareIconsLock = new();
    private readonly ApplicationUsageStore _store;
    private readonly DatePicker _startPicker = new() { Width = 132 };
    private readonly DatePicker _endPicker = new() { Width = 132 };
    private readonly UsageTimelineView _timeline = new();
    private readonly UsageTimelineView _audioTimeline = new();
    private readonly StackPanel _softwareList = new();
    private readonly StackPanel _detailList = new();
    private readonly StackPanel _audioSummaryList = new();
    private readonly TextBlock _audioEmptyState = new() { Text = "Nenhum dado de áudio neste período. O histórico é registrado somente após ativar o monitoramento.", Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(190, 30, 33, 40)), FontSize = 11, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center, Margin = new Thickness(24, 28, 24, 12), Padding = new Thickness(8) };
    private readonly TextBlock _rangeLabel = new();
    private readonly TextBlock _focusTotal = new();
    private readonly TextBlock _idleTotal = new();
    private readonly TextBlock _interactionTotal = new();
    private IReadOnlyList<ApplicationUsageSession> _segments = [];
    private IReadOnlyList<ApplicationAudioUsageSession> _audioSegments = [];
    private bool _showDetails;
    private Button? _softwareModeButton;
    private Button? _detailsModeButton;
    private Button? _audioModeButton;
    private ScrollViewer? _softwareScroll;
    private ScrollViewer? _detailScroll;
    private ScrollViewer? _audioScroll;
    private int _summaryMode;
    private Border? _timelinePanel;
    private Border? _summaryPanel;
    private int _loadGeneration;
    private DateTime _viewportStart;
    private DateTime _viewportEnd;
    private readonly DispatcherTimer _audioRefreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public ApplicationUsageReportWindow(ApplicationUsageStore store)
    {
        _store = store;
        Title = "Relatório de uso de aplicativos";
        Width = Math.Min(1250, SystemParameters.WorkArea.Width - 80);
        Height = Math.Min(800, SystemParameters.WorkArea.Height - 80);
        MinWidth = 760;
        MinHeight = 480;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new DockPanel { Margin = new Thickness(22) };
        var header = new Grid { Margin = new Thickness(0, 0, 0, 13) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleBar = new Border { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center };
        titleBar.Child = new TextBlock { Text = "Uso de aplicativos", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        header.Children.Add(titleBar);
        var close = CreateButton("×"); close.Width = 36; close.Height = 36; close.FontSize = 20; close.Click += (_, _) => Close();
        Grid.SetColumn(close, 1); header.Children.Add(close); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        var filters = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        _startPicker.SelectedDate = DateTime.Today;
        _endPicker.SelectedDate = DateTime.Today;
        StyleDatePicker(_startPicker);
        StyleDatePicker(_endPicker);
        _startPicker.Margin = new Thickness(6, 0, 8, 0);
        _endPicker.Margin = new Thickness(6, 0, 8, 0);
        filters.Children.Add(FilterLabel("De")); filters.Children.Add(_startPicker);
        filters.Children.Add(FilterLabel("Até")); filters.Children.Add(_endPicker);
        var today = CreateButton("Hoje"); today.Margin = new Thickness(4, 0, 0, 0);
        today.Click += async (_, _) => { _startPicker.SelectedDate = DateTime.Today; _endPicker.SelectedDate = DateTime.Today; await LoadRangeAsync(); };
        filters.Children.Add(today);
        var yesterday = CreateButton("Ontem"); yesterday.Margin = new Thickness(6, 0, 0, 0);
        yesterday.Click += async (_, _) => { _startPicker.SelectedDate = DateTime.Today.AddDays(-1); _endPicker.SelectedDate = DateTime.Today.AddDays(-1); await LoadRangeAsync(); };
        filters.Children.Add(yesterday);
        if (DateTime.Today.DayOfWeek == DayOfWeek.Monday)
        {
            var lastFriday = CreateButton("Sexta passada"); lastFriday.Margin = new Thickness(6, 0, 0, 0);
            lastFriday.Click += async (_, _) => { _startPicker.SelectedDate = DateTime.Today.AddDays(-3); _endPicker.SelectedDate = DateTime.Today.AddDays(-3); await LoadRangeAsync(); };
            filters.Children.Add(lastFriday);
        }
        var last7 = CreateButton("7 dias"); last7.Margin = new Thickness(6, 0, 0, 0);
        last7.Click += async (_, _) => { _endPicker.SelectedDate = DateTime.Today; _startPicker.SelectedDate = DateTime.Today.AddDays(-6); await LoadRangeAsync(); };
        filters.Children.Add(last7);
        var apply = CreateButton("Aplicar período"); apply.Margin = new Thickness(6, 0, 0, 0);
        apply.Click += async (_, _) => await LoadRangeAsync();
        filters.Children.Add(apply);
        var previous = CreateButton("‹"); previous.Margin = new Thickness(10, 0, 0, 0); previous.ToolTip = "Período anterior";
        previous.Click += async (_, _) => await ShiftViewportAsync(-1);
        filters.Children.Add(previous);
        var next = CreateButton("›"); next.Margin = new Thickness(3, 0, 0, 0); next.ToolTip = "Próximo período";
        next.Click += async (_, _) => await ShiftViewportAsync(1);
        filters.Children.Add(next);
        _rangeLabel.Foreground = Muted(); _rangeLabel.VerticalAlignment = VerticalAlignment.Center; _rangeLabel.Margin = new Thickness(14, 0, 0, 0);
        filters.Children.Add(_rangeLabel);
        DockPanel.SetDock(filters, Dock.Top); root.Children.Add(filters);

        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 3; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddKpi(kpis, 0, "TEMPO EM FOCO", _focusTotal, Color.FromRgb(180, 243, 106));
        AddKpi(kpis, 1, "TEMPO INATIVO", _idleTotal, Color.FromRgb(150, 155, 167));
        AddKpi(kpis, 2, "INTERAÇÕES", _interactionTotal, Color.FromRgb(110, 180, 245));
        DockPanel.SetDock(kpis, Dock.Top); root.Children.Add(kpis);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var timelinePanel = _timelinePanel = new Border { Background = PanelBrush(), BorderBrush = PanelBorder(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12), Margin = new Thickness(0, 0, 12, 0) };
        var timelineStack = new DockPanel();
        var hint = new TextBlock { Text = "Arraste a faixa para navegar e as extremidades para ajustar o período. Cinza: sem dados (PC desligado/suspenso ou monitoramento desativado).", Foreground = Muted(), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(hint, Dock.Bottom); timelineStack.Children.Add(hint);
        var focusView = new Grid();
        focusView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        focusView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        focusView.Children.Add(new TextBlock { Text = "Foco", Foreground = Muted(), FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
        Grid.SetRow(_timeline, 1); focusView.Children.Add(_timeline);
        var timelineContent = new Grid();
        timelineContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        timelineContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        timelineContent.Children.Add(focusView);
        var audioView = new Grid();
        audioView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        audioView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        audioView.Children.Add(new TextBlock { Text = "Áudio", Foreground = Muted(), FontSize = 11, Margin = new Thickness(0, 5, 0, 2) });
        Grid.SetRow(_audioTimeline, 1); audioView.Children.Add(_audioTimeline);
        Grid.SetRow(_audioEmptyState, 1); audioView.Children.Add(_audioEmptyState);
        Grid.SetRow(audioView, 1); timelineContent.Children.Add(audioView);
        timelinePanel.MinHeight = 450;
        var timelineLabel = new TextBlock { Text = "Linha do tempo", Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(timelineLabel, Dock.Top); timelineStack.Children.Add(timelineLabel);
        timelineStack.Children.Add(timelineContent);
        timelinePanel.Child = timelineStack;
        body.Children.Add(timelinePanel);

        var summary = _summaryPanel = new Border { Background = PanelBrush(), BorderBrush = PanelBorder(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12) };
        var summaryStack = new DockPanel();
        var summaryHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var summaryModes = new StackPanel { Orientation = Orientation.Horizontal };
        _softwareModeButton = CreateModeButton("Softwares"); _softwareModeButton.Click += (_, _) => SetSummaryMode(false);
        _detailsModeButton = CreateModeButton("Detalhes"); _detailsModeButton.Margin = new Thickness(5, 0, 0, 0); _detailsModeButton.Click += (_, _) => SetSummaryMode(true);
        _audioModeButton = CreateModeButton("Áudio"); _audioModeButton.Margin = new Thickness(5, 0, 0, 0); _audioModeButton.Click += (_, _) => SetSummaryMode(2);
        summaryModes.Children.Add(_softwareModeButton); summaryModes.Children.Add(_detailsModeButton); summaryModes.Children.Add(_audioModeButton);
        summaryHeader.Children.Add(summaryModes);
        DockPanel.SetDock(summaryHeader, Dock.Top); summaryStack.Children.Add(summaryHeader);
        var summaryLists = new Grid();
        _softwareScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _softwareList };
        _detailScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _detailList, Visibility = Visibility.Collapsed };
        var audioPanel = new Grid();
        audioPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        audioPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        audioPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var audioTitle = new TextBlock { Text = "Aplicativos com áudio ativo", Foreground = Muted(), FontSize = 11, Margin = new Thickness(0, 2, 0, 5) };
        audioPanel.Children.Add(audioTitle);
        var audioSubtitle = new TextBlock { Text = "Origem identificada pela sessão de áudio do Windows", Foreground = Muted(), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 5) };
        Grid.SetRow(audioSubtitle, 1); audioPanel.Children.Add(audioSubtitle);
        var audioItemsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _audioSummaryList };
        Grid.SetRow(audioItemsScroll, 2); audioPanel.Children.Add(audioItemsScroll);
        _audioScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = audioPanel, Visibility = Visibility.Collapsed };
        summaryLists.Children.Add(_softwareScroll);
        summaryLists.Children.Add(_detailScroll);
        summaryLists.Children.Add(_audioScroll);
        summaryStack.Children.Add(summaryLists);
        summary.Child = summaryStack;
        Grid.SetColumn(summary, 1); body.Children.Add(summary);
        root.Children.Add(body);
        Content = root;

        _timeline.RangeChanged += async (_, _) => await ZoomToSelectionAsync(_timeline);
        _audioTimeline.RangeChanged += async (_, _) => await ZoomToSelectionAsync(_audioTimeline);
        _timeline.SegmentHovered += (_, text) => _rangeLabel.Text = text ?? FormatRange();
        _audioTimeline.SegmentHovered += (_, text) => _rangeLabel.Text = text ?? FormatRange();
        _audioRefreshTimer.Tick += async (_, _) => await RefreshAudioTimelineAsync();
        _audioRefreshTimer.Start();
        Closed += (_, _) => _audioRefreshTimer.Stop();
        SetSummaryMode(0);
        _ = LoadRangeAsync();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
    }

    private async Task LoadRangeAsync()
    {
        if (_startPicker.SelectedDate is not { } selectedStart || _endPicker.SelectedDate is not { } selectedEnd || selectedEnd.Date < selectedStart.Date)
        {
            _rangeLabel.Text = "Selecione um intervalo válido.";
            return;
        }
        var start = selectedStart.Date;
        var end = selectedEnd.Date.AddDays(1);
        await LoadViewportAsync(start, end);
    }

    private async Task LoadViewportAsync(DateTime start, DateTime end)
    {
        if (end <= start) return;
        _viewportStart = start;
        _viewportEnd = end;
        _startPicker.SelectedDate = start.Date;
        _endPicker.SelectedDate = end.AddTicks(-1).Date;
        var localStart = new DateTimeOffset(start, TimeZoneInfo.Local.GetUtcOffset(start));
        var localEnd = new DateTimeOffset(end, TimeZoneInfo.Local.GetUtcOffset(end));
        var generation = Interlocked.Increment(ref _loadGeneration);
        _rangeLabel.Text = "Carregando…";
        var segmentsTask = Task.Run(() => _store.GetSegments(localStart, localEnd));
        var audioTask = Task.Run(() => _store.GetAudioSegments(localStart, localEnd));
        await Task.WhenAll(segmentsTask, audioTask);
        if (generation != _loadGeneration) return;
        _segments = segmentsTask.Result;
        _audioSegments = PreferBrowserPluginSegments(audioTask.Result);
        _audioEmptyState.Visibility = _audioSegments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _timeline.SetRange(start, end, _segments);
        _audioTimeline.SetRange(start, end, _audioSegments.Select(segment => new ApplicationUsageSession(segment.Id, segment.Id,
            segment.StartedAt, segment.EndedAt, $"{segment.ProcessName}{(string.IsNullOrWhiteSpace(segment.Site) ? "" : $" · {segment.Site}")} · {segment.Direction}", string.Empty, string.Empty,
            segment.ActiveSeconds, 0, 0, 0, 0, 0, 0, 0)).ToArray());
        UpdateSummary();
        UpdateAudioSummary();
    }

    private Task ZoomToSelectionAsync(UsageTimelineView timeline)
    {
        var zoom = ApplicationUsageReportPolicy.Zoom(timeline.RangeStart, timeline.RangeEnd, timeline.SelectionStart, timeline.SelectionEnd);
        return LoadViewportAsync(zoom.Start, zoom.End);
    }

    private Task ShiftViewportAsync(int direction)
    {
        var shifted = ApplicationUsageReportPolicy.Shift(_viewportStart, _viewportEnd, direction);
        return LoadViewportAsync(shifted.Start, shifted.End);
    }

    private void UpdateSummary()
    {
        var selectedStart = new DateTimeOffset(_timeline.SelectionStartLocal, TimeZoneInfo.Local.GetUtcOffset(_timeline.SelectionStartLocal));
        var selectedEnd = new DateTimeOffset(_timeline.SelectionEndLocal, TimeZoneInfo.Local.GetUtcOffset(_timeline.SelectionEndLocal));
        var selected = _segments.Where(segment => segment.EndedAt >= selectedStart && segment.StartedAt <= selectedEnd).ToArray();
        var rows = selected.GroupBy(segment => segment.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Name = group.Key,
                Active = group.Sum(segment => segment.ActiveSeconds),
                Idle = group.Sum(segment => segment.IdleSeconds),
                Clicks = group.Sum(segment => segment.LeftClicks),
                DoubleClicks = group.Sum(segment => segment.DoubleClicks),
                RightClicks = group.Sum(segment => segment.RightClicks),
                Shortcuts = group.Sum(segment => segment.Shortcuts),
                TypedKeys = group.Sum(segment => segment.TypedKeys),
                Scrolls = group.Sum(segment => segment.Scrolls)
            }).OrderByDescending(row => row.Active).ToList();
        var activeSeconds = rows.Sum(row => row.Active);
        var idleSeconds = rows.Sum(row => row.Idle);
        var interactions = rows.Sum(row => row.Clicks + row.RightClicks + row.Shortcuts + row.TypedKeys + row.Scrolls);
        _focusTotal.Text = FormatDuration(activeSeconds);
        _idleTotal.Text = FormatDuration(idleSeconds);
        _interactionTotal.Text = interactions.ToString("N0", CultureInfo.CurrentCulture);
        _softwareList.Children.Clear();
        _detailList.Children.Clear();
        _rangeLabel.Text = FormatRange();
        if (rows.Count == 0)
        {
            _softwareList.Children.Add(new TextBlock { Text = "Sem atividade registrada neste intervalo.", Foreground = Muted(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            _detailList.Children.Add(new TextBlock { Text = "Sem detalhes de atividade neste intervalo.", Foreground = Muted(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            return;
        }
        foreach (var row in rows)
        {
            var appBrush = ApplicationUsageColors.ForRank(rows.IndexOf(row));
            var card = new Border { Background = new SolidColorBrush(Color.FromRgb(39, 42, 50)), BorderBrush = appBrush, BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 7) };
            var content = new StackPanel();
            content.Children.Add(CreateSoftwareHeading(row.Name));
            content.Children.Add(new TextBlock { Text = $"Em foco {FormatDuration(row.Active)} · Inativo {FormatDuration(row.Idle)}", Foreground = appBrush, FontSize = 11, Margin = new Thickness(0, 3, 0, 0) });
            content.Children.Add(new TextBlock { Text = $"Cliques {row.Clicks} · Duplos {row.DoubleClicks} · Direito {row.RightClicks}\nAtalhos {row.Shortcuts} · Teclas de texto {row.TypedKeys} · Rolagens {row.Scrolls}", Foreground = Muted(), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            card.Child = content;
            _softwareList.Children.Add(card);
        }

        var details = ApplicationUsageReportPolicy.GroupDetails(selected.Select(segment => new ApplicationUsageDetailRecord(
            segment.ProcessName, segment.WindowTitle, segment.BrowserSite, segment.ActiveSeconds,
            segment.LeftClicks + segment.DoubleClicks + segment.RightClicks + segment.Shortcuts + segment.TypedKeys + segment.Scrolls))).ToList();
        for (var detailIndex = 0; detailIndex < details.Count; detailIndex++)
        {
            var detail = details[detailIndex];
            var color = ApplicationUsageColors.ForRank(detailIndex);
            var appContent = new StackPanel();
            var sourceProcess = selected.FirstOrDefault(segment =>
                string.Equals(GetDetailedIdentity(segment.ProcessName, segment.WindowTitle, segment.BrowserSite).Name, detail.Name, StringComparison.OrdinalIgnoreCase))?.ProcessName;
            appContent.Children.Add(CreateSoftwareHeading(detail.Name, sourceProcess ?? detail.Name));
            appContent.Children.Add(new TextBlock { Text = $"Em foco {FormatDuration(detail.ActiveSeconds)} · Interações {detail.Interactions:N0}", Foreground = color, FontSize = 10, Margin = new Thickness(0, 3, 0, 4) });
            foreach (var context in detail.Contexts)
                appContent.Children.Add(new TextBlock { Text = context, Foreground = Muted(), FontSize = 9, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(7, 1, 0, 1) });
            _detailList.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(39, 42, 50)), BorderBrush = color, BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 7), Child = appContent });
        }
    }

    private void SetSummaryMode(bool details) => SetSummaryMode(details ? 1 : 0);

    private void SetSummaryMode(int mode)
    {
        _summaryMode = mode;
        _showDetails = mode == 1;
        var active = new SolidColorBrush(Color.FromRgb(64, 79, 61));
        if (_softwareModeButton is not null) _softwareModeButton.Background = mode == 0 ? active : PanelBrush();
        if (_detailsModeButton is not null) _detailsModeButton.Background = mode == 1 ? active : PanelBrush();
        if (_audioModeButton is not null) _audioModeButton.Background = mode == 2 ? active : PanelBrush();
        if (_softwareScroll is not null) _softwareScroll.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_detailScroll is not null) _detailScroll.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_audioScroll is not null) _audioScroll.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (_timelinePanel is not null) _timelinePanel.Visibility = Visibility.Visible;
        if (_summaryPanel is not null)
        {
            Grid.SetColumn(_summaryPanel, 1);
            Grid.SetColumnSpan(_summaryPanel, 1);
        }
    }

    private void UpdateAudioSummary()
    {
        if (_audioSegments.Count == 0)
        {
            _audioSummaryList.Children.Clear();
            _audioSummaryList.Children.Add(new TextBlock { Text = "Sem atividade de áudio detectada neste período.", Foreground = Muted(), FontSize = 10, TextWrapping = TextWrapping.Wrap });
            return;
        }
        var start = new DateTimeOffset(_audioTimeline.SelectionStartLocal, TimeZoneInfo.Local.GetUtcOffset(_audioTimeline.SelectionStartLocal));
        var end = new DateTimeOffset(_audioTimeline.SelectionEndLocal, TimeZoneInfo.Local.GetUtcOffset(_audioTimeline.SelectionEndLocal));
        var audioRows = _audioSegments.Where(segment => segment.EndedAt >= start && segment.StartedAt <= end)
            .Select(segment => new ApplicationAudioDetailRecord(segment.ProcessName, segment.Direction, segment.StartedAt.ToLocalTime().DateTime, segment.EndedAt.ToLocalTime().DateTime, segment.ActiveSeconds, segment.Site));
        var rows = ApplicationUsageReportPolicy.GroupAudioDetails(audioRows);
        _audioSummaryList.Children.Clear();
        if (rows.Count == 0)
        {
            _audioSummaryList.Children.Add(new TextBlock { Text = "Sem atividade de áudio detectada na seleção.", Foreground = Muted(), FontSize = 10 });
            return;
        }
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            var content = new StackPanel();
            var color = ApplicationUsageColors.ForRank(rowIndex);
            var sourceProcess = row.Name.Split(" · ", 2, StringSplitOptions.None)[0];
            content.Children.Add(CreateSoftwareHeading(row.Name, sourceProcess));
            content.Children.Add(new TextBlock { Text = $"{string.Join(" / ", row.Directions)} · {FormatDuration(row.ActiveSeconds)}", Foreground = color, FontSize = 10, Margin = new Thickness(0, 3, 0, 0) });
            foreach (var context in row.Contexts) content.Children.Add(new TextBlock { Text = context, Foreground = Muted(), FontSize = 9, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(7, 2, 0, 0) });
            _audioSummaryList.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(39, 42, 50)), BorderBrush = color, BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 5), Child = content });
        }
    }

    private async Task RefreshAudioTimelineAsync()
    {
        if (!IsVisible || _viewportEnd <= _viewportStart) return;
        var localStart = new DateTimeOffset(_viewportStart, TimeZoneInfo.Local.GetUtcOffset(_viewportStart));
        var localEnd = new DateTimeOffset(_viewportEnd, TimeZoneInfo.Local.GetUtcOffset(_viewportEnd));
        try
        {
            var segments = PreferBrowserPluginSegments(await Task.Run(() => _store.GetAudioSegments(localStart, localEnd)));
            _audioSegments = segments;
            _audioEmptyState.Visibility = _audioSegments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _audioTimeline.SetRange(_viewportStart, _viewportEnd, segments.Select(segment => new ApplicationUsageSession(segment.Id, segment.Id,
                segment.StartedAt, segment.EndedAt, $"{segment.ProcessName}{(string.IsNullOrWhiteSpace(segment.Site) ? "" : $" · {segment.Site}")} · {segment.Direction}", string.Empty, string.Empty,
                segment.ActiveSeconds, 0, 0, 0, 0, 0, 0, 0)).ToArray(), preserveSelection: true);
            UpdateAudioSummary();
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        catch (IOException) { }
    }

    private static IReadOnlyList<ApplicationAudioUsageSession> PreferBrowserPluginSegments(IReadOnlyList<ApplicationAudioUsageSession> segments)
    {
        var pluginSegments = segments.Where(segment => !string.IsNullOrWhiteSpace(segment.Site)).ToArray();
        if (pluginSegments.Length == 0) return segments;
        return segments.Where(segment => !string.IsNullOrWhiteSpace(segment.Site) || !pluginSegments.Any(plugin =>
            SameBrowser(segment.ProcessName, plugin.ProcessName) &&
            string.Equals(segment.Direction, plugin.Direction, StringComparison.OrdinalIgnoreCase) &&
            segment.StartedAt < plugin.EndedAt && segment.EndedAt > plugin.StartedAt)).ToArray();
    }

    private static bool SameBrowser(string left, string right)
        => (left.Contains("chrome", StringComparison.OrdinalIgnoreCase) || left.Contains("edge", StringComparison.OrdinalIgnoreCase)) &&
           (right.Contains("chrome", StringComparison.OrdinalIgnoreCase) || right.Contains("edge", StringComparison.OrdinalIgnoreCase)) &&
           (left.Contains("chrome", StringComparison.OrdinalIgnoreCase) && right.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
            left.Contains("edge", StringComparison.OrdinalIgnoreCase) && right.Contains("edge", StringComparison.OrdinalIgnoreCase));

    private static (string Name, string Context) GetDetailedIdentity(string processName, string windowTitle, string browserSite)
        => ApplicationUsageReportPolicy.GetDetailedIdentity(processName, windowTitle, browserSite);

    private static FrameworkElement CreateSoftwareHeading(string name, string? processName = null)
    {
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center, ToolTip = name };
        var icon = GetSoftwareIcon(processName ?? name);
        if (icon is not null)
        {
            var image = new System.Windows.Controls.Image { Source = icon, Width = 20, Height = 20, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(image, Dock.Left);
            row.Children.Add(image);
        }
        row.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static ImageSource? GetSoftwareIcon(string processName)
    {
        lock (SoftwareIconsLock)
        {
            if (SoftwareIcons.TryGetValue(processName, out var cached)) return cached;
        }
        ImageSource? source = null;
        if (processName.Equals("JMD.App", StringComparison.OrdinalIgnoreCase) || processName.Equals("JMD", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri("pack://application:,,,/JMD.App;component/Assets/JMD.png", UriKind.Absolute);
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                source = image;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UriFormatException) { }
            lock (SoftwareIconsLock) SoftwareIcons[processName] = source;
            return source;
        }
        try
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName)))
            {
                using (process)
                {
                    string? path;
                    try { path = process.MainModule?.FileName; }
                    catch (System.ComponentModel.Win32Exception) { continue; }
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
                    using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if (icon is null) continue;
                    source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    source.Freeze();
                    break;
                }
            }
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        lock (SoftwareIconsLock) SoftwareIcons[processName] = source;
        return source;
    }

    private void AddKpi(Grid grid, int column, string caption, TextBlock value, Color accent)
    {
        var panel = new Border { Background = PanelBrush(), BorderBrush = PanelBorder(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12), Margin = new Thickness(column == 0 ? 0 : 5, 0, column == 2 ? 0 : 5, 0) };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = caption, Foreground = Muted(), FontSize = 9, FontWeight = FontWeights.SemiBold });
        value.Text = "0"; value.Foreground = new SolidColorBrush(accent); value.FontSize = 18; value.FontWeight = FontWeights.SemiBold; value.Margin = new Thickness(0, 2, 0, 0);
        stack.Children.Add(value); panel.Child = stack; Grid.SetColumn(panel, column); grid.Children.Add(panel);
    }

    private string FormatRange() => $"{_timeline.SelectionStartLocal:dd/MM HH:mm} – {_timeline.SelectionEndLocal:dd/MM HH:mm}";
    private static string FormatDuration(long seconds)
    {
        var duration = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return duration.TotalHours >= 1 ? $"{(int)duration.TotalHours}h {duration.Minutes:D2}m" : $"{duration.TotalMinutes:F0} min";
    }
    private static Brush Muted() => new SolidColorBrush(Color.FromRgb(150, 155, 167));
    private static Brush PanelBrush() => new SolidColorBrush(Color.FromRgb(30, 33, 40));
    private static Brush PanelBorder() => new SolidColorBrush(Color.FromRgb(49, 52, 61));
    private static TextBlock FilterLabel(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(190, 194, 204)), VerticalAlignment = VerticalAlignment.Center };
    private static Button CreateButton(string text) => new() { Content = text, Padding = new Thickness(9, 5, 9, 5), Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
    private static Button CreateModeButton(string text) => new() { Content = text, Padding = new Thickness(8, 4, 8, 4), Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, FontSize = 10 };

    private static void StyleDatePicker(DatePicker picker)
    {
        var dark = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        var neon = new SolidColorBrush(Color.FromRgb(180, 243, 106));
        var border = new SolidColorBrush(Color.FromRgb(74, 80, 68));
        picker.Background = dark;
        picker.Foreground = neon;
        picker.BorderBrush = border;
        picker.BorderThickness = new Thickness(1);
        picker.Padding = new Thickness(5, 3, 5, 3);
        picker.FontWeight = FontWeights.Bold;
        picker.Resources[typeof(System.Windows.Controls.Primitives.DatePickerTextBox)] = new Style(typeof(System.Windows.Controls.Primitives.DatePickerTextBox))
        {
            Setters =
            {
                new Setter(System.Windows.Controls.Control.BackgroundProperty, dark),
                new Setter(System.Windows.Controls.Control.ForegroundProperty, neon),
                new Setter(System.Windows.Controls.Control.BorderBrushProperty, border),
                new Setter(System.Windows.Controls.Control.FontWeightProperty, FontWeights.Bold),
                new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(5, 2, 5, 2))
            }
        };
        picker.CalendarStyle = new Style(typeof(System.Windows.Controls.Calendar))
        {
            Setters =
            {
                new Setter(System.Windows.Controls.Control.BackgroundProperty, dark),
                new Setter(System.Windows.Controls.Control.ForegroundProperty, neon),
                new Setter(System.Windows.Controls.Control.BorderBrushProperty, border)
            }
        };
    }
}

internal sealed class UsageTimelineView : FrameworkElement
{
    private IReadOnlyList<ApplicationUsageSession> _segments = [];
    private IReadOnlyList<UsageTimelineSegment> _visualSegments = [];
    private IReadOnlyDictionary<string, int> _colorRanks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private DateTime _rangeStart;
    private DateTime _rangeEnd;
    private DateTime _dragRangeStart;
    private DateTime _dragRangeEnd;
    private double _selectionStart;
    private double _selectionEnd = 1;
    private double _dragStart;
    private double _dragOriginalStart;
    private double _dragOriginalEnd;
    private DragMode _dragMode;
    private const double AxisLeft = 64;
    private const double AxisRight = 64;

    public event EventHandler? RangeChanged;
    public event EventHandler<string?>? SegmentHovered;
    public DateTime RangeStart => _rangeStart;
    public DateTime RangeEnd => _rangeEnd;
    public double SelectionStart => _selectionStart;
    public double SelectionEnd => _selectionEnd;
    public DateTime SelectionStartLocal => _rangeStart.AddTicks((long)((_rangeEnd - _rangeStart).Ticks * _selectionStart));
    public DateTime SelectionEndLocal => _rangeStart.AddTicks((long)((_rangeEnd - _rangeStart).Ticks * _selectionEnd));

    public UsageTimelineView()
    {
        Height = 160;
        MinHeight = 150;
        Focusable = true;
        MouseLeftButtonDown += StartDrag;
        MouseMove += Drag;
        MouseLeftButtonUp += EndDrag;
        MouseLeave += (_, _) => { if (_dragMode == DragMode.None) SegmentHovered?.Invoke(this, null); };
    }

    public void SetRange(DateTime start, DateTime end, IReadOnlyList<ApplicationUsageSession> segments, bool preserveSelection = false)
    {
        var previousStart = SelectionStartLocal;
        var previousEnd = SelectionEndLocal;
        _rangeStart = start;
        _rangeEnd = end;
        _segments = segments;
        var visual = new List<UsageTimelineSegment>();
        foreach (var segment in segments.OrderBy(item => item.StartedAt))
        {
            var segmentStart = segment.StartedAt.ToLocalTime().DateTime;
            var segmentEnd = segment.EndedAt.ToLocalTime().DateTime;
            if (visual.Count > 0 && string.Equals(visual[^1].ProcessName, segment.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                (segmentStart - visual[^1].End).TotalSeconds <= 2)
                visual[^1] = visual[^1] with
                {
                    End = segmentEnd > visual[^1].End ? segmentEnd : visual[^1].End,
                    ActiveSeconds = visual[^1].ActiveSeconds + segment.ActiveSeconds,
                    IdleSeconds = visual[^1].IdleSeconds + segment.IdleSeconds
                };
            else
                visual.Add(new UsageTimelineSegment(segment.ProcessName, segment.WindowTitle, segmentStart, segmentEnd,
                    segment.ActiveSeconds, segment.IdleSeconds));
        }
        _visualSegments = visual;
        _colorRanks = visual.GroupBy(segment => segment.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Name: group.Key, Seconds: group.Sum(segment => Math.Max(0, (segment.End - segment.Start).TotalSeconds))))
            .OrderByDescending(item => item.Seconds).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select((item, index) => (item.Name, index)).ToDictionary(item => item.Name, item => item.index, StringComparer.OrdinalIgnoreCase);
        if (preserveSelection && previousEnd > previousStart && previousStart >= start && previousEnd <= end)
        {
            var rangeTicks = Math.Max(1, (end - start).Ticks);
            _selectionStart = (double)(previousStart - start).Ticks / rangeTicks;
            _selectionEnd = (double)(previousEnd - start).Ticks / rangeTicks;
        }
        else
        {
            _selectionStart = 0;
            _selectionEnd = 1;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var width = Math.Max(1, ActualWidth - AxisLeft - AxisRight);
        var totalHours = Math.Max(1, (_rangeEnd - _rangeStart).TotalHours);
        var stepHours = totalHours <= 30 ? 2 : totalHours <= 168 ? 24 : 24 * 7;
        var axisPen = new Pen(new SolidColorBrush(Color.FromRgb(74, 78, 88)), 1);
        var muted = new SolidColorBrush(Color.FromRgb(150, 155, 167));
        var typeface = new Typeface("Segoe UI");
        for (var offset = 0d; offset <= totalHours + .001; offset += stepHours)
        {
            var x = AxisLeft + width * offset / totalHours;
            var tick = _rangeStart.AddHours(Math.Min(totalHours, offset));
            var caption = totalHours <= 30 ? tick.ToString("HH:mm", CultureInfo.CurrentCulture) : tick.ToString("dd/MM", CultureInfo.CurrentCulture);
            var label = new FormattedText(caption, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawingContext.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, AxisLeft, AxisLeft + width - label.Width), 7));
            drawingContext.DrawLine(axisPen, new Point(x, 28), new Point(x, 112));
        }

        const double trackTop = 43;
        const double trackHeight = 42;
        drawingContext.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(42, 45, 53)), null, new Rect(AxisLeft, trackTop, width, trackHeight), 5, 5);
        var totalTicks = Math.Max(1, (_rangeEnd - _rangeStart).Ticks);
        var covered = _visualSegments
            .Select(segment => (Start: segment.Start, End: segment.End))
            .Where(interval => interval.End > _rangeStart && interval.Start < _rangeEnd)
            .Select(interval => (Start: interval.Start < _rangeStart ? _rangeStart : interval.Start, End: interval.End > _rangeEnd ? _rangeEnd : interval.End))
            .OrderBy(interval => interval.Start).ToList();
        var cursor = _rangeStart;
        foreach (var interval in covered)
        {
            if (interval.Start > cursor) DrawNoData(cursor, interval.Start);
            if (interval.End > cursor) cursor = interval.End;
        }
        if (cursor < _rangeEnd) DrawNoData(cursor, _rangeEnd);

        void DrawNoData(DateTime gapStart, DateTime gapEnd)
        {
            var x = AxisLeft + width * Math.Clamp((double)(gapStart - _rangeStart).Ticks / totalTicks, 0, 1);
            var gapWidth = Math.Max(0, width * Math.Clamp((double)(gapEnd - gapStart).Ticks / totalTicks, 0, 1));
            drawingContext.DrawRectangle(new SolidColorBrush(Color.FromRgb(70, 73, 82)), null, new Rect(x, trackTop, gapWidth, trackHeight));
            if (gapWidth >= 48)
            {
                var gapCaption = new FormattedText("Sem dados", CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 9, new SolidColorBrush(Color.FromRgb(205, 208, 216)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawingContext.DrawText(gapCaption, new Point(x + 4, trackTop + (trackHeight - gapCaption.Height) / 2));
            }
        }

        foreach (var segment in _visualSegments)
        {
            var clippedStart = segment.Start < _rangeStart ? _rangeStart : segment.Start;
            var clippedEnd = segment.End > _rangeEnd ? _rangeEnd : segment.End;
            if (clippedEnd < clippedStart) continue;
            var startFraction = Math.Clamp((double)(clippedStart - _rangeStart).Ticks / totalTicks, 0, 1);
            var endFraction = Math.Clamp((double)(clippedEnd - _rangeStart).Ticks / totalTicks, 0, 1);
            if (endFraction <= startFraction) endFraction = Math.Min(1, startFraction + .00035);
            var rect = new Rect(AxisLeft + startFraction * width, trackTop + 3, Math.Max(1.5, (endFraction - startFraction) * width), trackHeight - 6);
            var appBrush = ApplicationUsageColors.ForRank(_colorRanks.GetValueOrDefault(segment.ProcessName));
            var measuredSeconds = Math.Max(0, segment.ActiveSeconds) + Math.Max(0, segment.IdleSeconds);
            if (measuredSeconds <= 0 || segment.IdleSeconds <= 0)
            {
                drawingContext.DrawRoundedRectangle(appBrush, null, rect, 3, 3);
                continue;
            }

            var activeFraction = Math.Clamp((double)Math.Max(0, segment.ActiveSeconds) / measuredSeconds, 0, 1);
            var activeWidth = rect.Width * activeFraction;
            if (activeWidth > 0.75)
                drawingContext.DrawRoundedRectangle(appBrush, null, new Rect(rect.X, rect.Y, activeWidth, rect.Height), 3, 3);

            var idleRect = new Rect(rect.X + activeWidth, rect.Y, Math.Max(0, rect.Width - activeWidth), rect.Height);
            if (idleRect.Width <= 0.5) continue;
            var appColor = ((SolidColorBrush)appBrush).Color;
            var idleFill = new SolidColorBrush(Color.FromArgb(45, appColor.R, appColor.G, appColor.B));
            var hatchPen = new Pen(new SolidColorBrush(Color.FromArgb(220, appColor.R, appColor.G, appColor.B)), 1.2);
            drawingContext.DrawRoundedRectangle(idleFill, null, idleRect, 3, 3);
            drawingContext.PushClip(new RectangleGeometry(idleRect));
            const double hatchSpacing = 7;
            for (var hatchX = idleRect.Left - idleRect.Height; hatchX < idleRect.Right; hatchX += hatchSpacing)
                drawingContext.DrawLine(hatchPen, new Point(hatchX, idleRect.Bottom), new Point(hatchX + idleRect.Height, idleRect.Top));
            drawingContext.Pop();
        }

        var selectedLeft = AxisLeft + width * _selectionStart;
        var selectedRight = AxisLeft + width * _selectionEnd;
        var outsideBrush = new SolidColorBrush(Color.FromArgb(118, 10, 12, 16));
        drawingContext.DrawRectangle(outsideBrush, null, new Rect(AxisLeft, trackTop, Math.Max(0, selectedLeft - AxisLeft), trackHeight));
        drawingContext.DrawRectangle(outsideBrush, null, new Rect(selectedRight, trackTop, Math.Max(0, AxisLeft + width - selectedRight), trackHeight));
        drawingContext.DrawRectangle(null, new Pen(Brushes.White, 1.5), new Rect(selectedLeft, trackTop, Math.Max(1, selectedRight - selectedLeft), trackHeight));
        drawingContext.DrawRoundedRectangle(Brushes.White, null, new Rect(selectedLeft - 4, trackTop - 5, 8, trackHeight + 10), 3, 3);
        drawingContext.DrawRoundedRectangle(Brushes.White, null, new Rect(selectedRight - 4, trackTop - 5, 8, trackHeight + 10), 3, 3);
        var startCaption = new FormattedText(SelectionStartLocal.ToString("dd/MM HH:mm", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var endCaption = new FormattedText(SelectionEndLocal.ToString("dd/MM HH:mm", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(startCaption, new Point(Math.Clamp(selectedLeft - startCaption.Width / 2, AxisLeft, AxisLeft + width - startCaption.Width), 100));
        drawingContext.DrawText(endCaption, new Point(Math.Clamp(selectedRight - endCaption.Width / 2, AxisLeft, AxisLeft + width - endCaption.Width), 100));
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        var x = ToFraction(e.GetPosition(this).X);
        _dragStart = x; _dragOriginalStart = _selectionStart; _dragOriginalEnd = _selectionEnd;
        _dragRangeStart = _rangeStart; _dragRangeEnd = _rangeEnd;
        _dragMode = _selectionEnd - _selectionStart >= .999 && x > .04 && x < .96 ? DragMode.Pan
            : Math.Abs(x - _selectionStart) < .025 ? DragMode.Start
            : Math.Abs(x - _selectionEnd) < .025 ? DragMode.End
            : x > _selectionStart && x < _selectionEnd ? DragMode.Move
            : x < _selectionStart ? DragMode.Start : DragMode.End;
        CaptureMouse(); e.Handled = true;
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        var pointerX = e.GetPosition(this).X;
        var rawX = (pointerX - AxisLeft) / Math.Max(1, ActualWidth - AxisLeft - AxisRight);
        var x = Math.Clamp(rawX, 0, 1);
        if (_dragMode == DragMode.None)
        {
            var time = _rangeStart.AddTicks((long)((_rangeEnd - _rangeStart).Ticks * x));
            var segment = _visualSegments.FirstOrDefault(candidate => candidate.Start <= time && candidate.End >= time);
            SegmentHovered?.Invoke(this, segment is null ? "Sem dados gravados neste período" : $"{segment.ProcessName} · {segment.Start:dd/MM HH:mm:ss}–{segment.End:dd/MM HH:mm:ss}{(string.IsNullOrWhiteSpace(segment.WindowTitle) ? string.Empty : $" · {segment.WindowTitle}")}");
            return;
        }
        if (_dragMode == DragMode.Start && rawX < 0)
        {
            var oldStart = _rangeStart; var oldEnd = _rangeEnd; var fixedEnd = SelectionEndLocal;
            var expanded = ApplicationUsageReportPolicy.ExpandAtBoundary(oldStart, oldEnd, earlier: true, overshoot: -rawX);
            var expandedStart = expanded.Start;
            _rangeStart = expandedStart;
            _selectionStart = 0;
            _selectionEnd = Math.Clamp((double)(fixedEnd - expandedStart).Ticks / Math.Max(1, (_rangeEnd - expandedStart).Ticks), .0002, 1);
            InvalidateVisual();
            return;
        }
        if (_dragMode == DragMode.End && rawX > 1)
        {
            var oldStart = _rangeStart; var oldEnd = _rangeEnd; var fixedStart = SelectionStartLocal;
            var expanded = ApplicationUsageReportPolicy.ExpandAtBoundary(oldStart, oldEnd, earlier: false, overshoot: rawX - 1);
            var expandedEnd = expanded.End;
            _rangeEnd = expandedEnd;
            _selectionStart = Math.Clamp((double)(fixedStart - _rangeStart).Ticks / Math.Max(1, (expandedEnd - _rangeStart).Ticks), 0, .9998);
            _selectionEnd = 1;
            InvalidateVisual();
            return;
        }
        var delta = x - _dragStart;
        switch (_dragMode)
        {
            case DragMode.Start: _selectionStart = Math.Clamp(x, 0, _selectionEnd - .0002); break;
            case DragMode.End: _selectionEnd = Math.Clamp(x, _selectionStart + .0002, 1); break;
            case DragMode.Move:
                var span = _dragOriginalEnd - _dragOriginalStart;
                _selectionStart = Math.Clamp(_dragOriginalStart + delta, 0, 1 - span);
                _selectionEnd = _selectionStart + span;
                break;
            case DragMode.Pan:
                var shiftTicks = (long)((_dragRangeEnd - _dragRangeStart).Ticks * delta);
                _rangeStart = _dragRangeStart.AddTicks(-shiftTicks);
                _rangeEnd = _dragRangeEnd.AddTicks(-shiftTicks);
                break;
        }
        InvalidateVisual();
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        _dragMode = DragMode.None; ReleaseMouseCapture(); RangeChanged?.Invoke(this, EventArgs.Empty); e.Handled = true;
    }

    private double ToFraction(double x) => Math.Clamp((x - AxisLeft) / Math.Max(1, ActualWidth - AxisLeft - AxisRight), 0, 1);
    private sealed record UsageTimelineSegment(string ProcessName, string WindowTitle, DateTime Start, DateTime End, long ActiveSeconds, long IdleSeconds);
    private enum DragMode { None, Start, End, Move, Pan }
}

internal static class ApplicationUsageColors
{
    private static readonly Color[] Palette = [
        Color.FromRgb(82, 154, 214), Color.FromRgb(218, 155, 72), Color.FromRgb(151, 112, 215), Color.FromRgb(75, 177, 143),
        Color.FromRgb(211, 105, 124), Color.FromRgb(81, 177, 187), Color.FromRgb(186, 188, 84), Color.FromRgb(104, 132, 203),
        Color.FromRgb(230, 116, 45), Color.FromRgb(73, 194, 224), Color.FromRgb(198, 91, 185), Color.FromRgb(144, 191, 71),
        Color.FromRgb(240, 194, 73), Color.FromRgb(100, 110, 224), Color.FromRgb(50, 160, 125), Color.FromRgb(228, 91, 91),
        Color.FromRgb(178, 143, 94), Color.FromRgb(126, 190, 220), Color.FromRgb(198, 143, 221), Color.FromRgb(127, 174, 97)];
    public static Brush ForRank(int rank) => new SolidColorBrush(Palette[Math.Abs(rank) % Palette.Length]);
    public static Brush For(string value)
    {
        var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(value) & 0x7fffffff;
        return new SolidColorBrush(Palette[hash % Palette.Length]);
    }
}
