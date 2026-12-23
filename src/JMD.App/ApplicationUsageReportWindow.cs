using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private readonly TextBlock _rangeLabel = new();
    private readonly TextBlock _focusTotal = new();
    private readonly TextBlock _idleTotal = new();
    private readonly TextBlock _interactionTotal = new();
    private IReadOnlyList<ApplicationUsageSession> _segments = [];
    private IReadOnlyList<ApplicationAudioUsageSession> _audioSegments = [];
    private bool _showDetails;
    private bool _showAudio;
    private Button? _softwareModeButton;
    private Button? _detailsModeButton;
    private Button? _focusModeButton;
    private Button? _audioModeButton;
    private int _loadGeneration;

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
        var timelinePanel = new Border { Background = PanelBrush(), BorderBrush = PanelBorder(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12), Margin = new Thickness(0, 0, 12, 0) };
        var timelineStack = new DockPanel();
        var hint = new TextBlock { Text = "Arraste a seleção para ajustar o intervalo. Cinza: sem dados (PC desligado/suspenso ou monitoramento desativado).", Foreground = Muted(), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(hint, Dock.Bottom); timelineStack.Children.Add(hint);
        var focusView = new StackPanel();
        focusView.Children.Add(_timeline);
        var audioView = new Grid { Visibility = Visibility.Collapsed };
        audioView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(225) });
        audioView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        audioView.Children.Add(_audioTimeline);
        var audioSummary = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var audioSummaryTitle = new TextBlock { Text = "Tempo com atividade de áudio por aplicativo", Foreground = Muted(), FontSize = 11, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(audioSummaryTitle, Dock.Top); audioSummary.Children.Add(audioSummaryTitle);
        audioSummary.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _audioSummaryList });
        Grid.SetRow(audioSummary, 1); audioView.Children.Add(audioSummary);
        var timelineContent = new Grid();
        timelineContent.Children.Add(focusView);
        timelineContent.Children.Add(audioView);
        var timelineHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _focusModeButton = CreateModeButton("Foco"); _focusModeButton.Click += (_, _) => SetTimelineMode(false);
        _audioModeButton = CreateModeButton("Áudio"); _audioModeButton.Margin = new Thickness(5, 0, 0, 0); _audioModeButton.Click += (_, _) => SetTimelineMode(true);
        var timelineModes = new StackPanel { Orientation = Orientation.Horizontal };
        timelineModes.Children.Add(_focusModeButton); timelineModes.Children.Add(_audioModeButton);
        DockPanel.SetDock(timelineModes, Dock.Right); timelineHeader.Children.Add(timelineModes);
        var timelineLabel = new TextBlock { Text = "Linha do tempo", Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        timelineHeader.Children.Add(timelineLabel);
        DockPanel.SetDock(timelineHeader, Dock.Top); timelineStack.Children.Add(timelineHeader);
        timelineStack.Children.Add(timelineContent);
        timelinePanel.Child = timelineStack;
        body.Children.Add(timelinePanel);

        var summary = new Border { Background = PanelBrush(), BorderBrush = PanelBorder(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12) };
        var summaryStack = new DockPanel();
        var summaryHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var summaryModes = new StackPanel { Orientation = Orientation.Horizontal };
        _softwareModeButton = CreateModeButton("Softwares usados"); _softwareModeButton.Click += (_, _) => SetSummaryMode(false);
        _detailsModeButton = CreateModeButton("Detalhes"); _detailsModeButton.Margin = new Thickness(5, 0, 0, 0); _detailsModeButton.Click += (_, _) => SetSummaryMode(true);
        summaryModes.Children.Add(_softwareModeButton); summaryModes.Children.Add(_detailsModeButton);
        summaryHeader.Children.Add(summaryModes);
        DockPanel.SetDock(summaryHeader, Dock.Top); summaryStack.Children.Add(summaryHeader);
        var summaryLists = new Grid();
        summaryLists.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _softwareList });
        summaryLists.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _detailList, Visibility = Visibility.Collapsed });
        summaryStack.Children.Add(summaryLists);
        summary.Child = summaryStack;
        Grid.SetColumn(summary, 1); body.Children.Add(summary);
        root.Children.Add(body);
        Content = root;

        _timeline.RangeChanged += (_, _) => UpdateSummary();
        _audioTimeline.RangeChanged += (_, _) => UpdateAudioSummary();
        _timeline.SegmentHovered += (_, text) => _rangeLabel.Text = text ?? FormatRange();
        _audioTimeline.SegmentHovered += (_, text) => _rangeLabel.Text = text ?? FormatRange();
        SetSummaryMode(false);
        SetTimelineMode(false);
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
        var end = selectedEnd.Date;
        var localStart = new DateTimeOffset(start, TimeZoneInfo.Local.GetUtcOffset(start));
        var localEnd = new DateTimeOffset(end.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(end.AddDays(1)));
        var generation = Interlocked.Increment(ref _loadGeneration);
        _rangeLabel.Text = "Carregando…";
        var segmentsTask = Task.Run(() => _store.GetSegments(localStart, localEnd));
        var audioTask = Task.Run(() => _store.GetAudioSegments(localStart, localEnd));
        await Task.WhenAll(segmentsTask, audioTask);
        if (generation != _loadGeneration) return;
        _segments = segmentsTask.Result;
        _audioSegments = audioTask.Result;
        _timeline.SetRange(start, end.AddDays(1), _segments);
        _audioTimeline.SetRange(start, end.AddDays(1), _audioSegments.Select(segment => new ApplicationUsageSession(segment.Id, segment.Id,
            segment.StartedAt, segment.EndedAt, $"{segment.ProcessName} · {segment.Direction}", string.Empty, string.Empty,
            segment.ActiveSeconds, 0, 0, 0, 0, 0, 0)).ToArray());
        UpdateSummary();
        UpdateAudioSummary();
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
                Windows = group.Select(segment => segment.WindowTitle).Where(title => !string.IsNullOrWhiteSpace(title)).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray()
            }).OrderByDescending(row => row.Active).ToList();
        var activeSeconds = rows.Sum(row => row.Active);
        var idleSeconds = rows.Sum(row => row.Idle);
        var interactions = rows.Sum(row => row.Clicks + row.RightClicks + row.Shortcuts + row.TypedKeys);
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
            var card = new Border { Background = new SolidColorBrush(Color.FromRgb(39, 42, 50)), BorderBrush = ApplicationUsageColors.For(row.Name), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 7) };
            var content = new StackPanel();
            content.Children.Add(CreateSoftwareHeading(row.Name));
            content.Children.Add(new TextBlock { Text = $"Em foco {FormatDuration(row.Active)} · Inativo {FormatDuration(row.Idle)}", Foreground = ApplicationUsageColors.For(row.Name), FontSize = 11, Margin = new Thickness(0, 3, 0, 0) });
            content.Children.Add(new TextBlock { Text = $"Cliques {row.Clicks} · Duplos {row.DoubleClicks} · Direito {row.RightClicks}\nAtalhos {row.Shortcuts} · Teclas de texto {row.TypedKeys}", Foreground = Muted(), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            if (row.Windows.Length > 0)
                content.Children.Add(new TextBlock { Text = string.Join(" · ", row.Windows), Foreground = Muted(), FontSize = 9, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            card.Child = content;
            _softwareList.Children.Add(card);
        }

        var details = selected.Select(segment => (Segment: segment, Identity: GetDetailedIdentity(segment.ProcessName, segment.WindowTitle, segment.BrowserSite)))
            .GroupBy(item => item.Segment.ProcessName, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var applicationGroup in details)
        {
            var appActive = applicationGroup.Sum(item => item.Segment.ActiveSeconds);
            var appInteractions = applicationGroup.Sum(item => item.Segment.LeftClicks + item.Segment.DoubleClicks + item.Segment.RightClicks + item.Segment.Shortcuts + item.Segment.TypedKeys);
            var appContent = new StackPanel();
            appContent.Children.Add(CreateSoftwareHeading(applicationGroup.Key, applicationGroup.Key));
            appContent.Children.Add(new TextBlock { Text = $"Em foco {FormatDuration(appActive)} · Interações {appInteractions:N0}", Foreground = ApplicationUsageColors.For(applicationGroup.Key), FontSize = 10, Margin = new Thickness(0, 3, 0, 4) });
            foreach (var contextGroup in applicationGroup.GroupBy(item => item.Identity.Name, StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Sum(item => item.Segment.ActiveSeconds)))
            {
                var first = contextGroup.First();
                var active = contextGroup.Sum(item => item.Segment.ActiveSeconds);
                var contextInteractions = contextGroup.Sum(item => item.Segment.LeftClicks + item.Segment.DoubleClicks + item.Segment.RightClicks + item.Segment.Shortcuts + item.Segment.TypedKeys);
                appContent.Children.Add(new TextBlock { Text = $"↳ {contextGroup.Key} · {FormatDuration(active)} · {contextInteractions:N0} interações", Foreground = Muted(), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(7, 1, 0, 1) });
                if (!string.IsNullOrWhiteSpace(first.Identity.Context) && !contextGroup.Key.Equals(applicationGroup.Key, StringComparison.OrdinalIgnoreCase))
                    appContent.Children.Add(new TextBlock { Text = first.Identity.Context, Foreground = Muted(), FontSize = 9, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(17, 0, 0, 3) });
            }
            _detailList.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(39, 42, 50)), BorderBrush = ApplicationUsageColors.For(applicationGroup.Key), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 7), Child = appContent });
        }
    }

    private void SetSummaryMode(bool details)
    {
        _showDetails = details;
        if (_softwareModeButton is not null) _softwareModeButton.Background = details ? PanelBrush() : new SolidColorBrush(Color.FromRgb(64, 79, 61));
        if (_detailsModeButton is not null) _detailsModeButton.Background = details ? new SolidColorBrush(Color.FromRgb(64, 79, 61)) : PanelBrush();
        _softwareList.Visibility = details ? Visibility.Collapsed : Visibility.Visible;
        _detailList.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetTimelineMode(bool audio)
    {
        _showAudio = audio;
        if (_audioTimeline.Parent is not Grid audioView) return;
        if (audioView.Parent is not Grid timelineContent) return;
        timelineContent.Children[0].Visibility = audio ? Visibility.Collapsed : Visibility.Visible;
        audioView.Visibility = audio ? Visibility.Visible : Visibility.Collapsed;
        if (_focusModeButton is not null) _focusModeButton.Background = audio ? PanelBrush() : new SolidColorBrush(Color.FromRgb(64, 79, 61));
        if (_audioModeButton is not null) _audioModeButton.Background = audio ? new SolidColorBrush(Color.FromRgb(64, 79, 61)) : PanelBrush();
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
        var rows = _audioSegments.Where(segment => segment.EndedAt >= start && segment.StartedAt <= end)
            .GroupBy(segment => (segment.ProcessName, segment.Direction))
            .Select(group => (group.Key.ProcessName, group.Key.Direction, Seconds: group.Sum(segment => segment.ActiveSeconds)))
            .OrderByDescending(row => row.Seconds).ToArray();
        _audioSummaryList.Children.Clear();
        if (rows.Length == 0)
        {
            _audioSummaryList.Children.Add(new TextBlock { Text = "Sem atividade de áudio detectada na seleção.", Foreground = Muted(), FontSize = 10 });
            return;
        }
        foreach (var row in rows)
        {
            var content = new StackPanel();
            content.Children.Add(CreateSoftwareHeading(row.ProcessName, row.ProcessName));
            content.Children.Add(new TextBlock { Text = $"{row.Direction} · {FormatDuration(row.Seconds)}", Foreground = ApplicationUsageColors.For(row.ProcessName), FontSize = 10, Margin = new Thickness(0, 3, 0, 0) });
            _audioSummaryList.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(39, 42, 50)), BorderBrush = ApplicationUsageColors.For(row.ProcessName), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 5), Child = content });
        }
    }

    private static (string Name, string Context) GetDetailedIdentity(string processName, string windowTitle, string browserSite)
    {
        var title = (windowTitle ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(browserSite))
            return (FormatSiteName(browserSite), $"Navegador: {processName} · {browserSite}");
        var browserSuffix = processName.ToLowerInvariant() switch
        {
            "chrome" => " - Google Chrome",
            "msedge" => " - Microsoft Edge",
            "firefox" => " - Mozilla Firefox",
            "brave" => " - Brave",
            _ => string.Empty
        };
        if (browserSuffix.Length == 0) return (string.IsNullOrWhiteSpace(title) ? processName : title, string.IsNullOrWhiteSpace(title) ? string.Empty : processName);

        var tabTitle = title;
        if (tabTitle.EndsWith(browserSuffix, StringComparison.OrdinalIgnoreCase))
            tabTitle = tabTitle[..^browserSuffix.Length].Trim();
        if (string.IsNullOrWhiteSpace(tabTitle)) tabTitle = processName;
        var separator = tabTitle.LastIndexOf(" - ", StringComparison.Ordinal);
        if (separator > 0) tabTitle = tabTitle[..separator].Trim();
        return (tabTitle, $"Navegador: {processName} · título da janela: {title}");
    }

    private static string FormatSiteName(string host)
    {
        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (normalized == "chat.google.com") return "Google Chat";
        if (normalized == "mail.google.com") return "Gmail";
        if (normalized == "meet.google.com") return "Google Meet";
        if (normalized == "drive.google.com") return "Google Drive";
        if (normalized == "docs.google.com") return "Google Docs";
        if (normalized == "calendar.google.com") return "Google Calendar";
        if (normalized.StartsWith("www.", StringComparison.Ordinal)) normalized = normalized[4..];
        return normalized;
    }

    private static FrameworkElement CreateSoftwareHeading(string name, string? processName = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = GetSoftwareIcon(processName ?? name);
        if (icon is not null)
            row.Children.Add(new System.Windows.Controls.Image { Source = icon, Width = 20, Height = 20, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static ImageSource? GetSoftwareIcon(string processName)
    {
        lock (SoftwareIconsLock)
        {
            if (SoftwareIcons.TryGetValue(processName, out var cached)) return cached;
        }
        ImageSource? source = null;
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
}

internal sealed class UsageTimelineView : FrameworkElement
{
    private IReadOnlyList<ApplicationUsageSession> _segments = [];
    private IReadOnlyList<UsageTimelineSegment> _visualSegments = [];
    private DateTime _rangeStart;
    private DateTime _rangeEnd;
    private double _selectionStart;
    private double _selectionEnd = 1;
    private double _dragStart;
    private double _dragOriginalStart;
    private double _dragOriginalEnd;
    private DragMode _dragMode;
    private const double AxisLeft = 38;
    private const double AxisRight = 14;

    public event EventHandler? RangeChanged;
    public event EventHandler<string?>? SegmentHovered;
    public DateTime SelectionStartLocal => _rangeStart.AddTicks((long)((_rangeEnd - _rangeStart).Ticks * _selectionStart));
    public DateTime SelectionEndLocal => _rangeStart.AddTicks((long)((_rangeEnd - _rangeStart).Ticks * _selectionEnd));

    public UsageTimelineView()
    {
        Height = 225;
        MinHeight = 225;
        Focusable = true;
        MouseLeftButtonDown += StartDrag;
        MouseMove += Drag;
        MouseLeftButtonUp += EndDrag;
        MouseLeave += (_, _) => { if (_dragMode == DragMode.None) SegmentHovered?.Invoke(this, null); };
    }

    public void SetRange(DateTime start, DateTime end, IReadOnlyList<ApplicationUsageSession> segments)
    {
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
                visual[^1] = visual[^1] with { End = segmentEnd > visual[^1].End ? segmentEnd : visual[^1].End };
            else
                visual.Add(new UsageTimelineSegment(segment.ProcessName, segment.WindowTitle, segmentStart, segmentEnd));
        }
        _visualSegments = visual;
        _selectionStart = 0;
        _selectionEnd = 1;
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
            drawingContext.DrawLine(axisPen, new Point(x, 28), new Point(x, 130));
        }

        const double trackTop = 53;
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
            drawingContext.DrawRoundedRectangle(ApplicationUsageColors.For(segment.ProcessName), null, rect, 3, 3);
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
        drawingContext.DrawText(startCaption, new Point(Math.Clamp(selectedLeft - startCaption.Width / 2, AxisLeft, AxisLeft + width - startCaption.Width), 112));
        drawingContext.DrawText(endCaption, new Point(Math.Clamp(selectedRight - endCaption.Width / 2, AxisLeft, AxisLeft + width - endCaption.Width), 112));

        var zoomTitle = new FormattedText("Zoom do período selecionado", CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(zoomTitle, new Point(AxisLeft, 132));
        const double zoomTop = 151;
        const double zoomHeight = 37;
        drawingContext.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(42, 45, 53)), null, new Rect(AxisLeft, zoomTop, width, zoomHeight), 5, 5);
        var selectedStart = SelectionStartLocal;
        var selectedEnd = SelectionEndLocal;
        var selectedTicks = Math.Max(1, (selectedEnd - selectedStart).Ticks);
        var selectedSegments = _visualSegments
            .Select(segment => (Segment: segment, Start: segment.Start < selectedStart ? selectedStart : segment.Start, End: segment.End > selectedEnd ? selectedEnd : segment.End))
            .Where(item => item.End > item.Start)
            .OrderBy(item => item.Start)
            .ToArray();
        var zoomCursor = selectedStart;
        foreach (var item in selectedSegments)
        {
            if (item.Start > zoomCursor) DrawZoomGap(zoomCursor, item.Start);
            var left = AxisLeft + width * (double)(item.Start - selectedStart).Ticks / selectedTicks;
            var right = AxisLeft + width * (double)(item.End - selectedStart).Ticks / selectedTicks;
            drawingContext.DrawRoundedRectangle(ApplicationUsageColors.For(item.Segment.ProcessName), null,
                new Rect(left, zoomTop + 3, Math.Max(1.5, right - left), zoomHeight - 6), 3, 3);
            if (item.End > zoomCursor) zoomCursor = item.End;
        }
        if (zoomCursor < selectedEnd) DrawZoomGap(zoomCursor, selectedEnd);

        void DrawZoomGap(DateTime gapStart, DateTime gapEnd)
        {
            var left = AxisLeft + width * (double)(gapStart - selectedStart).Ticks / selectedTicks;
            var gapWidth = width * (double)(gapEnd - gapStart).Ticks / selectedTicks;
            drawingContext.DrawRectangle(new SolidColorBrush(Color.FromRgb(70, 73, 82)), null, new Rect(left, zoomTop, gapWidth, zoomHeight));
            if (gapWidth >= 48)
            {
                var caption = new FormattedText("Sem dados", CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 9, new SolidColorBrush(Color.FromRgb(205, 208, 216)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawingContext.DrawText(caption, new Point(left + 4, zoomTop + (zoomHeight - caption.Height) / 2));
            }
        }

        var zoomStartCaption = new FormattedText(selectedStart.ToString("dd/MM HH:mm:ss", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 9, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var zoomEndCaption = new FormattedText(selectedEnd.ToString("dd/MM HH:mm:ss", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 9, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(zoomStartCaption, new Point(AxisLeft, 194));
        drawingContext.DrawText(zoomEndCaption, new Point(Math.Max(AxisLeft, AxisLeft + width - zoomEndCaption.Width), 194));
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        var x = ToFraction(e.GetPosition(this).X);
        _dragStart = x; _dragOriginalStart = _selectionStart; _dragOriginalEnd = _selectionEnd;
        _dragMode = Math.Abs(x - _selectionStart) < .025 ? DragMode.Start
            : Math.Abs(x - _selectionEnd) < .025 ? DragMode.End
            : x > _selectionStart && x < _selectionEnd ? DragMode.Move
            : x < _selectionStart ? DragMode.Start : DragMode.End;
        CaptureMouse(); e.Handled = true;
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        var x = ToFraction(e.GetPosition(this).X);
        if (_dragMode == DragMode.None)
        {
            var time = _rangeStart.AddTicks((long)((_rangeEnd - _rangeStart).Ticks * x));
            var segment = _visualSegments.FirstOrDefault(candidate => candidate.Start <= time && candidate.End >= time);
            SegmentHovered?.Invoke(this, segment is null ? "Sem dados gravados neste período" : $"{segment.ProcessName} · {segment.Start:dd/MM HH:mm:ss}–{segment.End:dd/MM HH:mm:ss}{(string.IsNullOrWhiteSpace(segment.WindowTitle) ? string.Empty : $" · {segment.WindowTitle}")}");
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
        }
        InvalidateVisual();
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        _dragMode = DragMode.None; ReleaseMouseCapture(); RangeChanged?.Invoke(this, EventArgs.Empty); e.Handled = true;
    }

    private double ToFraction(double x) => Math.Clamp((x - AxisLeft) / Math.Max(1, ActualWidth - AxisLeft - AxisRight), 0, 1);
    private sealed record UsageTimelineSegment(string ProcessName, string WindowTitle, DateTime Start, DateTime End);
    private enum DragMode { None, Start, End, Move }
}

internal static class ApplicationUsageColors
{
    private static readonly Color[] Palette = [Color.FromRgb(82, 154, 214), Color.FromRgb(151, 112, 215), Color.FromRgb(75, 177, 143), Color.FromRgb(218, 155, 72), Color.FromRgb(211, 105, 124), Color.FromRgb(81, 177, 187), Color.FromRgb(186, 188, 84), Color.FromRgb(104, 132, 203)];
    public static Brush For(string value)
    {
        var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(value) & 0x7fffffff;
        return new SolidColorBrush(Palette[hash % Palette.Length]);
    }
}
