using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using JMD.Core;
using JMD.Tools;
using JMD.Windows;
using Microsoft.Data.Sqlite;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;
using Orientation = System.Windows.Controls.Orientation;
using FormsScreen = System.Windows.Forms.Screen;
using MessageBox = System.Windows.MessageBox;
using NAudio.Wave;

namespace JMD.App;

public partial class MainWindow : Window
{
    private const int MaxWakeRecognitionHistoryEntries = 100;
    private const int HistoryPageSize = 15;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const uint WindowDisplayAffinityNone = 0;
    private const uint WindowDisplayAffinityExcludeFromCapture = 0x11;
    private const int DwmWindowCornerPreferenceAttribute = 33;
    private const int DwmWindowCornerPreferenceRound = 2;
    private readonly SettingsStore _settingsStore = new();
    private readonly UserSettings _settings;
    private ConversionHistoryStore? _historyStore;
    private ConversionHistoryRecorder? _historyRecorder;
    private readonly SqlInListTransformation _transformation = new();
    private readonly StructuredDataFormatter _structuredDataFormatter = new();
    private readonly SqlInConversionGuard _conversionGuard = new();
    private readonly WindowsClipboard _clipboard = new();
    private readonly KeyboardAutomation _keyboard = new();
    private readonly FocusedTextAutomation _focusedText;
    private readonly ComputerPowerController _computerPower = new();
    private readonly WindowsDisplayAwakeService _displayAwake = new();
    private VoiceWakeWordService? _voiceWakeWord;
    private JmdNotificationWindow? _jeyProcessingNotification;
    private JmdNotificationWindow? _audioDebugNotification;
    private MediaPlayer? _historyAudioPlayer;
    private string? _historyAudioPlaybackPath;
    private bool _updatingVoiceWakeWordToggle;
    private bool _updatingVoiceDebugToggle;
    private bool _updatingVoiceRecognitionDebugToggle;
    private bool _loadingJeyModelSettings;
    private string? _downloadingVoiceModel;
    private string? _benchmarkAudioPath;
    private string? _benchmarkRecordedAudioPath;
    private bool _benchmarkRunning;
    private WaveInEvent? _benchmarkRecorder;
    private MemoryStream? _benchmarkRecordingBuffer;
    private readonly object _benchmarkRecordingLock = new();
    private readonly System.Windows.Threading.DispatcherTimer _benchmarkRecordingTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTimeOffset _benchmarkRecordingStartedAt;
    private readonly System.Windows.Threading.DispatcherTimer _memoryRefreshTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly System.Windows.Threading.DispatcherTimer _hotkeyRecoveryTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly System.Windows.Threading.DispatcherTimer _foregroundAppHotkeyTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly System.Windows.Threading.DispatcherTimer _audioDebugTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTimeOffset _audioDebugDeadline;
    private string _audioDebugLatestTranscript = "Aguardando transcrição…";
    private readonly SelectionTransformer _selectionTransformer;
    private readonly ObservableCollection<CommandRow> _commands = [];
    private readonly AppNavigationState _navigation = new();
    private ICollectionView? _commandView;
    private readonly List<ShortcutRow> _shortcutRows = [];
    private readonly Dictionary<string, Border> _shortcutCards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> _shortcutEditors = new(StringComparer.Ordinal);
    private TextBox? _shortcutSearchBox;
    private TextBlock? _shortcutSearchEmptyState;
    private CommandRow? _editingInlineCommand;
    private bool _inlinePreviousHotkeysPausedForSearch;
    private readonly DraftStack _draftStack = new();
    private readonly Dictionary<string, TextBlock> _shortcutStatusLabels = new(StringComparer.Ordinal);
    private GlobalHotkeyService? _hotkeys;
    private IntPtr _previousWindow;
    private bool _closingForExit;
    private bool _hotkeysPausedForSettings;
    private bool _hotkeysPausedForSearch;
    private uint _temporarilyDisabledProcessId;
    private bool _conversionRunning;
    private bool _updatingKeepAwakeToggle;
    private bool _updatingCaptureExclusionToggle;
    private bool _usesRoundedWindowRegion;
    private bool _loadingAdvancedNotificationToggle;
    private bool _loadingStartWithWindowsToggle;
    private bool _loadingTodoTaskSolutionSetting;
    private bool _loadingNotificationSchedule;
    private bool _loadingAdvancedSoundSettings;
    private bool _showingDialog;
    private bool _workflowRecording;
    private TodoTaskEditWindow? _activeTodoTaskEditWindow;
    private bool _checkingUpdates;
    private readonly AsyncLocal<CommandExecutionContext?> _commandExecutionContext = new();
    private IntPtr _dictationTargetWindow;
    private IntPtr _wakeWordTargetWindow;
    private bool _wakeWordTargetIsEditable;
    private bool _wakeWordTargetCaptured;
    private bool _dictationHasInsertedText;
    private string _wakeRecognitionPartial = string.Empty;
    private long? _historyTargetId;
    private int _historyPageIndex;
    private int _historyPageCount;
    private readonly ObservableCollection<WakeRecognitionHistoryRow> _wakeRecognitionHistory = [];
    private readonly TodoTaskStore _todoTaskStore;
    private readonly ObservableCollection<TodoTask> _todoTasks;
    private ApplicationUsageStore? _applicationUsageStore;
    private ApplicationUsageTracker? _applicationUsageTracker;
    private ApplicationAudioUsageTracker? _applicationAudioUsageTracker;
    private ApplicationUsageReportWindow? _applicationUsageReportWindow;
    private string? _applicationUsageDatabasePath;
    private bool _loadingApplicationUsageToggle;
    private TodoTaskPanelWindow? _todoTaskPanel;
    private TodoTaskReportWindow? _todoTaskReportWindow;
    private JmdroidApiServer? _jmdroidApiServer;
    private readonly Dictionary<string, JmdNotificationWindow> _jmdroidPairingNotifications = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dismissedJmdroidPairingRequests = new(StringComparer.Ordinal);
    private string? _lastJmdroidApiStartError;
    private readonly Dictionary<string, AndroidScreenShareWindow> _androidScreenShareWindows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string ShareId, CancellationTokenSource Cancellation)> _desktopScreenCaptures = new(StringComparer.Ordinal);
    private TodoTaskApiService? _todoTaskApiService;
    private DesktopTaskApiClient? _desktopTaskApiClient;
    private bool _checkingRemoteTaskReminders;
    private DateTime _lastRemoteTaskReminderCheck = DateTime.MinValue;
    private readonly HashSet<string> _remoteTaskReminderNotifications = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CriticalTaskReminderWindow> _criticalTaskReminderWindows = new(StringComparer.Ordinal);
    private AndroidSettingsPanel? _androidSettingsPanel;
    private DesktopConnectionsPanel? _desktopConnectionsPanel;
    private readonly System.Windows.Threading.DispatcherTimer _todoReminderTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly System.Windows.Threading.DispatcherTimer _recurrenceRecoveryTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly System.Windows.Threading.DispatcherTimer _backupScheduleTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private bool _loadingBackupSettings;
    private bool _backupRunning;
    private readonly System.Windows.Threading.DispatcherTimer _jmdroidApiRetryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly List<RecentNotification> _recentNotifications = [];
    private int _notificationReplayIndex;
    private DateTimeOffset _notificationReplayVisibleUntil;
    private bool _notificationReplayIsActive;
    private long _notificationReplayGeneration;

    public event Action<string, string, bool, NotificationClickTarget, TimeSpan, Action?>? TrayNotification;
    public bool IsVoiceWakeWordEnabled => _settings.VoiceWakeWordEnabled;
    public int PairedJmdroidDeviceCount => _settings.JmdroidDevices.Count;

    public void ToggleVoiceWakeWordFromTray()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ToggleVoiceWakeWordFromTray));
            return;
        }
        SetVoiceWakeWordEnabled(!_settings.VoiceWakeWordEnabled);
    }

    public MainWindow()
    {
        InitializeComponent();
        AndroidSettingsPage.IsVisibleChanged += (_, _) => Topmost = !AndroidSettingsPage.IsVisible;
        VoiceRecognitionDebugHistory.ItemsSource = _wakeRecognitionHistory;
        FooterVersionText.Text = $"v{GetInstalledVersion()}";
        _settings = _settingsStore.Load();
        InitializeBackupSettings();
        var appDataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD");
        _applicationUsageDatabasePath = Path.Combine(appDataDirectory, "app-usage.db");
        if (_settings.ApplicationUsageTrackingEnabled)
        {
            try { StartApplicationUsageTracking(); }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                _settings.ApplicationUsageTrackingEnabled = false;
                try { _settingsStore.Save(_settings); } catch (Exception saveException) when (saveException is IOException or UnauthorizedAccessException) { }
                SetStatus($"Não foi possível iniciar o monitoramento de uso: {exception.Message}", false);
            }
        }
        _todoTaskStore = new TodoTaskStore(Path.Combine(appDataDirectory, "tasks.db"));
        var legacyTasksPath = Path.Combine(appDataDirectory, "tasks.json");
        List<TodoTask> legacyTasks = [];
        try
        {
            if (File.Exists(legacyTasksPath))
                legacyTasks = JsonSerializer.Deserialize<List<TodoTask>>(File.ReadAllText(legacyTasksPath)) ?? [];
        }
        catch (JsonException) { }
        _todoTaskStore.ImportLegacyOnce(legacyTasks.Select(ToTodoTaskEntry));
        _todoTasks = new ObservableCollection<TodoTask>(_todoTaskStore.GetAll().Select(FromTodoTaskEntry));
        EnsureRecurringOccurrences();
        _todoReminderTimer.Tick += CheckTodoTaskReminders;
        _todoReminderTimer.Start();
        _recurrenceRecoveryTimer.Tick += (_, _) => EnsureRecurringOccurrences();
        _recurrenceRecoveryTimer.Start();
        _backupScheduleTimer.Tick += BackupScheduleTimer_Tick;
        _backupScheduleTimer.Start();
        _audioDebugTimer.Tick += AudioDebugTimer_Tick;
        IsVisibleChanged += (_, _) => UpdateAudioDebugNotification();
        JeySettingsPage.IsVisibleChanged += (_, _) => UpdateAudioDebugNotification();
        HideFromCaptureToggle.Visibility = ScreenCaptureExclusionPolicy.IsSupported(Environment.OSVersion.Version)
            ? Visibility.Visible : Visibility.Collapsed;
        ConfigureDefaultVoiceCommands();
        _updatingKeepAwakeToggle = true;
        KeepAwakeToggle.IsChecked = _settings.KeepAwakeEnabled;
        _updatingKeepAwakeToggle = false;
        _updatingCaptureExclusionToggle = true;
        HideFromCaptureToggle.IsChecked = _settings.HideFromScreenCapture;
        _updatingCaptureExclusionToggle = false;
        _updatingVoiceWakeWordToggle = true;
        VoiceWakeWordToggle.IsChecked = _settings.VoiceWakeWordEnabled;
        _updatingVoiceWakeWordToggle = false;
        _updatingVoiceDebugToggle = true;
        VoiceDebugToggle.IsChecked = _settings.VoiceDebugEnabled;
        _updatingVoiceDebugToggle = false;
        _updatingVoiceRecognitionDebugToggle = true;
        VoiceRecognitionDebugToggle.IsChecked = _settings.VoiceWakeRecognitionDebugEnabled;
        VoiceRecognitionDebugPanel.Visibility = _settings.VoiceWakeRecognitionDebugEnabled ? Visibility.Visible : Visibility.Collapsed;
        UpdateVoiceRecognitionDebugText();
        _updatingVoiceRecognitionDebugToggle = false;
        _loadingJeyModelSettings = true;
        JeyAdditionalWakeWordsTextBox.Text = _settings.JeyAdditionalWakeWords;
        ClosedWakeWordGrammarToggle.IsChecked = _settings.JeyWakeWordClosedGrammarEnabled;
        ClosedCommandGrammarToggle.IsChecked = _settings.JeyCommandClosedGrammarEnabled;
        WakeWordMinimumConfidenceSlider.Value = _settings.JeyWakeWordMinimumConfidencePercent;
        UpdateWakeWordMinimumConfidenceText(_settings.JeyWakeWordMinimumConfidencePercent);
        CommandMinimumConfidenceSlider.Value = _settings.JeyCommandMinimumConfidencePercent;
        UpdateCommandMinimumConfidenceText(_settings.JeyCommandMinimumConfidencePercent);
        SelectVoiceModel(PortugueseModelCombo, _settings.JeyPortugueseModel);
        SelectVoiceModel(EnglishModelCombo, _settings.JeyEnglishModel);
        _loadingJeyModelSettings = false;
        UpdateVoiceModelStatuses();
        if (_settings.KeepAwakeEnabled && !_displayAwake.SetEnabled(true))
            SetStatus("A preferência para manter a tela ativa foi carregada, mas o Windows não aceitou a solicitação.", false);
        if (_settings.PreferredDelimiter is not (null or "," or "|" or ";" or "\r\n" or "\n" or "\r"))
            _settings.PreferredDelimiter = null;
        SqlDelimiterPicker.SelectedIndex = _settings.PreferredDelimiter switch
        {
            "," => 1, "|" => 2, ";" => 3, "\r\n" or "\n" or "\r" => 4, _ => 0
        };
        SqlDelimiterPicker.SelectionChanged += SqlDelimiterPicker_SelectionChanged;
        _loadingAdvancedNotificationToggle = true;
        AdvancedNotificationsToggle.IsChecked = _settings.UseJmdNotifications;
        _loadingAdvancedNotificationToggle = false;
        _loadingStartWithWindowsToggle = true;
        StartWithWindowsToggle.IsChecked = _settings.StartWithWindows;
        _loadingStartWithWindowsToggle = false;
        _loadingApplicationUsageToggle = true;
        ApplicationUsageTrackingToggle.IsChecked = _settings.ApplicationUsageTrackingEnabled;
        _loadingApplicationUsageToggle = false;
        _loadingTodoTaskSolutionSetting = true;
        TodoTaskSolutionDescriptionToggle.IsChecked = _settings.AllowTodoTaskSolutionDescription;
        _loadingTodoTaskSolutionSetting = false;
        _loadingNotificationSchedule = true;
        NotificationScheduleToggle.IsChecked = _settings.NotificationScheduleEnabled;
        RemoteTaskNotificationsToggle.IsChecked = _settings.NotifyRemoteTodoTasks;
        NotificationWeekdaysToggle.IsChecked = _settings.NotificationWeekdays;
        NotificationSaturdayToggle.IsChecked = _settings.NotificationSaturdays;
        NotificationSundayToggle.IsChecked = _settings.NotificationSundays;
        var notificationTimes = Enumerable.Range(0, 96).Select(index => TimeSpan.FromMinutes(index * 15).ToString(@"hh\:mm")).ToArray();
        NotificationStartCombo.ItemsSource = notificationTimes;
        NotificationEndCombo.ItemsSource = notificationTimes;
        NotificationStartCombo.SelectedItem = notificationTimes.Contains(_settings.NotificationStartTime) ? _settings.NotificationStartTime : "09:00";
        NotificationEndCombo.SelectedItem = notificationTimes.Contains(_settings.NotificationEndTime) ? _settings.NotificationEndTime : "17:00";
        _settings.NotificationStartTime = (string)NotificationStartCombo.SelectedItem;
        _settings.NotificationEndTime = (string)NotificationEndCombo.SelectedItem;
        _loadingNotificationSchedule = false;
        _settings.ShortcutActivatedSound = ActivationSoundService.Normalize(_settings.ShortcutActivatedSound, ActivationSoundService.Classic);
        _settings.VoiceCommandFoundSound = ActivationSoundService.Normalize(_settings.VoiceCommandFoundSound, ActivationSoundService.Classic);
        _settings.JeyRecognizedSound = ActivationSoundService.Normalize(_settings.JeyRecognizedSound, ActivationSoundService.Classic);
        _settings.TaskReminderSound = ActivationSoundService.Normalize(_settings.TaskReminderSound, ActivationSoundService.Soft);
        _settings.TodoTaskStepCompletedSound = ActivationSoundService.Normalize(_settings.TodoTaskStepCompletedSound, ActivationSoundService.Chime);
        _settings.TodoTaskCompletedSound = ActivationSoundService.Normalize(_settings.TodoTaskCompletedSound, ActivationSoundService.LevelClear);
        _loadingAdvancedSoundSettings = true;
        SelectAdvancedSound(ShortcutSoundCombo, _settings.ShortcutActivatedSound);
        SelectAdvancedSound(VoiceCommandSoundCombo, _settings.VoiceCommandFoundSound);
        SelectAdvancedSound(JeySoundCombo, _settings.JeyRecognizedSound);
        SelectAdvancedSound(TaskReminderSoundCombo, _settings.TaskReminderSound);
        SelectAdvancedSound(TaskStepCompletedSoundCombo, _settings.TodoTaskStepCompletedSound);
        SelectAdvancedSound(TodoTaskCompletedSoundCombo, _settings.TodoTaskCompletedSound);
        _loadingAdvancedSoundSettings = false;
        if (_settings.HistoryRetentionDays is < 1 or > 3650)
            _settings.HistoryRetentionDays = 15;
        try
        {
            var historyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", "history.db");
            _historyStore = new ConversionHistoryStore(historyPath);
            _historyRecorder = new ConversionHistoryRecorder(_historyStore);
            _historyStore.DeleteOlderThan(_settings.HistoryRetentionDays);
            _draftStack.RestoreFromHistory(_historyStore.GetDraftHistory());
            if (_historyStore.GetLatest() is { } lastConversion &&
                (lastConversion.CommandName == "Montar SQL IN" ||
                 lastConversion.CommandName.StartsWith("Substituir seleção", StringComparison.Ordinal)))
                _conversionGuard.Remember(lastConversion.BeforeValue, lastConversion.AfterValue);
        }
        catch (Exception exception)
        {
            SetStatus($"O histórico está indisponível: {exception.Message}", false);
        }
        _selectionTransformer = new SelectionTransformer(_clipboard, _keyboard);
        _focusedText = new FocusedTextAutomation(_keyboard);
        BuildCommands();
        CommandsList.ItemsSource = _commands;
        _commandView = CollectionViewSource.GetDefaultView(_commands);
        _commandView.Filter = item => item is CommandRow command && command.Visible;
        _commandView.SortDescriptions.Add(new SortDescription(nameof(CommandRow.SearchRank), ListSortDirection.Ascending));
        _commandView.SortDescriptions.Add(new SortDescription(nameof(CommandRow.Name), ListSortDirection.Ascending));
        BuildSettingsPanel();
        BuildSnippetManagementPage();
        if (_settings.VoiceWakeWordEnabled)
        {
            try { StartVoiceWakeWord(); }
            catch (Exception exception)
            {
                _settings.VoiceWakeWordEnabled = false;
                StopVoiceWakeWord();
                UpdateVoiceWakeWordToggle(false);
                try { _settingsStore.Save(_settings); }
                catch (Exception saveException) when (saveException is IOException or UnauthorizedAccessException) { }
                SetVoiceWakeWordUnavailable(exception);
            }
        }
        if (_settings.VoiceWakeRecognitionDebugEnabled) StartAudioDebugSession();
        HistoryRetentionBox.Text = _settings.HistoryRetentionDays.ToString(CultureInfo.InvariantCulture);
        RefreshHistory();
        SourceInitialized += MainWindow_SourceInitialized;
        _memoryRefreshTimer.Tick += (_, _) => RefreshMemoryStatus();
        _memoryRefreshTimer.Start();
        _jmdroidApiRetryTimer.Tick += async (_, _) => await RetryJmdroidApiForNetworkDiscoveryAsync();
        _hotkeyRecoveryTimer.Tick += (_, _) =>
        {
            if (!_hotkeysPausedForSettings && !_hotkeysPausedForSearch)
                RegisterConfiguredShortcuts(reportCustomFailures: false);
        };
        _foregroundAppHotkeyTimer.Tick += (_, _) => CheckForegroundAppHotkeyScope();
        _foregroundAppHotkeyTimer.Start();
        InitializeApplicationToolbox();
        RefreshMemoryStatus();
        _benchmarkRecordingTimer.Tick += BenchmarkRecordingTimer_Tick;
        Closing += MainWindow_Closing;
        Loaded += MainWindow_Loaded;
        IsVisibleChanged += MainWindow_IsVisibleChanged;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        _ = BackfillWorkflowIconsAsync();
    }

    private async Task BackfillWorkflowIconsAsync()
    {
        var workflows = _settings.CustomShortcuts
            .Where(item => string.IsNullOrWhiteSpace(item.IconDataUrl) && string.IsNullOrWhiteSpace(item.IconTarget))
            .ToArray();
        if (workflows.Length == 0) return;

        using var concurrency = new SemaphoreSlim(3);
        var resolved = await Task.WhenAll(workflows.Select(async workflow =>
        {
            await concurrency.WaitAsync();
            try
            {
                var icon = await WorkflowIconService.ResolveAsync(workflow.Steps);
                return (Workflow: workflow, Icon: icon);
            }
            finally { concurrency.Release(); }
        }));

        var changed = false;
        foreach (var result in resolved)
        {
            if (!_settings.CustomShortcuts.Contains(result.Workflow) || result.Icon is null) continue;
            result.Workflow.IconTarget = result.Icon.Target;
            result.Workflow.IconDataUrl = result.Icon.DataUrl;
            var row = _commands.FirstOrDefault(command => command.Id == result.Workflow.Id);
            if (row is not null) row.IconDataUrl = result.Icon.DataUrl;
            changed = true;
        }
        if (!changed) return;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CriticalErrorLog.Write("Salvar ícones dos workflows", exception);
        }
    }

    private void MainWindow_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || !_settings.HideFromScreenCapture ||
            !ScreenCaptureExclusionPolicy.IsSupported(Environment.OSVersion.Version))
            return;

        if (!TryRefreshCaptureExclusion(this))
            SetStatus("O Windows não aceitou ocultar a janela do JMD nas capturas.", false);
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        // EnsureHandle initializes shortcuts while the background window is hidden,
        // before WPF attaches its root visual on the first Show().
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!;
        _usesRoundedWindowRegion = !TrySetNativeRoundedCorners(source.Handle);
        if (_usesRoundedWindowRegion)
        {
            ApplyRoundedWindowRegion();
            SizeChanged += (_, _) => Dispatcher.BeginInvoke(new Action(ApplyRoundedWindowRegion));
        }
        _hotkeys = new GlobalHotkeyService(source);
        _hotkeys.HotkeyPressed += id => Dispatcher.BeginInvoke(new Action(() => _ = HandleHotkeyAsync(id)));
        RegisterConfiguredShortcuts(resetRegistrations: true);
        _hotkeyRecoveryTimer.Start();
        RefreshCommandStatuses();
        RefreshShortcutStatuses();
    }

    private void Header_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void BuildCommands()
    {
        _commands.Add(new CommandRow("clipboard", "Formatar clipboard para SQL IN",
            "Converte os valores copiados em uma lista SQL entre apóstrofos.", ShortcutDefaults.ForCommand("clipboard")));
        _commands.Add(new CommandRow("selection", "Substituir seleção formatada",
            "Copia o texto selecionado, formata e cola o resultado no lugar.", ShortcutDefaults.ForCommand("selection")));
        _commands.Add(new CommandRow("upperCase", "UpperCase · Maiúsculas",
            "Copia a seleção, transforma em maiúsculas e cola no lugar.", GetShortcut("upperCase")));
        _commands.Add(new CommandRow("lowerCase", "LowerCase · Minúsculas",
            "Copia a seleção, transforma em minúsculas e cola no lugar.", GetShortcut("lowerCase")));
        _commands.Add(new CommandRow("titleCase", "TitleCase · Título",
            "Capitaliza as palavras da seleção, mantendo preposições em minúsculas.", GetShortcut("titleCase")));
        _commands.Add(new CommandRow("jsonPretty", "Formatar",
            "Identifica JSON ou XML e aplica indentação ao conteúdo selecionado.", ShortcutDefaults.ForCommand("jsonPretty")));
        _commands.Add(new CommandRow("jsonCompact", "Compactar",
            "Identifica JSON ou XML e remove espaços e quebras de linha.", ShortcutDefaults.ForCommand("jsonCompact")));
        _commands.Add(new CommandRow("snippets", "Inserir texto salvo",
            "Busca pelo título e cola o texto escolhido no aplicativo anterior.", ShortcutDefaults.ForCommand("snippets")));
        _commands.Add(new CommandRow("saveSnippet", "Salvar seleção como texto",
            "Copia a seleção e pede um título para salvá-la.", ShortcutDefaults.ForCommand("saveSnippet")));
        _commands.Add(new CommandRow("draftSave", "Salvar rascunho",
            "Salva a seleção ou a linha do cursor e limpa o campo.", ShortcutDefaults.ForCommand("draftSave")));
        _commands.Add(new CommandRow("draftRestore", "Usar rascunho",
            "Guarda o conteúdo atual e recupera o último rascunho.", ShortcutDefaults.ForCommand("draftRestore")));
        _commands.Add(new CommandRow("repeatNotification", "Repetir notificação",
            "Reexibe a mais recente. Enquanto ela estiver visível, pressione novamente para ver a anterior.", GetShortcut("repeatNotification")));
        _commands.Add(new CommandRow("searchFiles", "Buscar texto em arquivos",
            "Procura um trecho de texto em arquivos e pastas, incluindo caminhos de rede.", GetShortcut("searchFiles")));
        _commands.Add(new CommandRow("copyExplorerPaths", "Copiar caminhos do Explorer",
            "Copia os caminhos completos dos arquivos e pastas selecionados no Windows Explorer.", GetShortcut("copyExplorerPaths")));
        _commands.Add(new CommandRow("applicationUsageReport", "Relatório de uso de aplicativos",
            "Mostra a linha do tempo de aplicativos em foco, tempo ocioso e interações.", GetShortcut("applicationUsageReport")));
        _commands.Add(new CommandRow("todoCreate", "Criar tarefa",
            "Abre o cadastro de uma tarefa e aproveita o texto selecionado na descrição.", GetShortcut("todoCreate"))
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("todoCreate")
        });
        _commands.Add(new CommandRow("todoAppendSelection", "Acrescentar seleção a uma tarefa",
            "Escolhe uma tarefa ativa e acrescenta a URL, o anexo ou o texto selecionado.", GetShortcut("todoAppendSelection"))
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("todoAppendSelection")
        });
        _commands.Add(new CommandRow("todoPanel", "Abrir painel de tarefas",
            "Mostra as tarefas em aberto no painel lateral.", GetShortcut("todoPanel"))
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("todoPanel")
        });
        _commands.Add(new CommandRow("todoPanelClose", "Fechar painel de tarefas",
            "Fecha o painel lateral de tarefas.", GetShortcut("todoPanelClose"))
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("todoPanelClose")
        });
        _commands.Add(new CommandRow("screenShare", "Ver tela do celular",
            "Abre a tela de um Android conectado e solicita autorização para transmitir.", GetShortcut("screenShare"))
        {
            IconGlyph = "🤖",
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("screenShare")
        });
        _commands.Add(new CommandRow("desktopScreenShare", "Ver tela do computador no celular",
            "Transmite a tela principal do computador para um Android conectado.", GetShortcut("desktopScreenShare"))
        {
            IconGlyph = "🖥️",
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("desktopScreenShare")
        });
        _commands.Add(new CommandRow("about", "Abrir Sobre", "Abre a tela Sobre do JMD.", "Sem atalho")
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("about")
        });
        _commands.Add(new CommandRow("checkUpdates", "Verificar atualizações JMD", "Abre Sobre e consulta uma nova versão.", "Sem atalho")
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("checkUpdates")
        });
        _commands.Add(new CommandRow("disableJmdForApp", "Desabilitar JMD neste aplicativo", "Suspende os outros atalhos enquanto este aplicativo estiver em primeiro plano.", GetShortcut("disableJmdForApp")));
        _commands.Add(new CommandRow("enableJmdForApp", "Habilitar JMD neste aplicativo", "Reativa os atalhos do JMD imediatamente.", GetShortcut("enableJmdForApp")));
        _commands.Add(new CommandRow("transcribe", "Transcrever", "Digita a fala reconhecida pelo Jey; uma pausa de 3 segundos encerra.", "Sem atalho")
        {
            VoicePhrasesDisplay = GetVoicePhrasesDisplay("transcribe")
        });
        foreach (var powerCommand in SystemPowerCommandCatalog.All)
        {
            _commands.Add(new CommandRow(powerCommand.Id, powerCommand.Name, powerCommand.Description, GetShortcut(powerCommand.Id))
            {
                VoicePhrasesDisplay = GetVoicePhrasesDisplay(powerCommand.Id)
            });
        }
        _commands.Add(new CommandRow("createCustomShortcut", "Criar atalho personalizado",
            "Abre o Workflow Studio para criar e editar automações visuais.", "Sem atalho"));
        _commands.Add(new CommandRow("applicationToolbox", "Toolbox deste aplicativo",
            "Mostra ou esconde os botões JMD personalizados sobre o aplicativo em foco.", GetShortcut("applicationToolbox")));
        _commands.Add(new CommandRow("workflowStudio", "Workflow Studio · Gravar interações",
            "Abre a toolbox em overlay para gravar, revisar e salvar interações como workflow.", GetShortcut("workflowStudio")));
        foreach (var shortcut in _settings.CustomShortcuts)
        {
            var row = new CommandRow(shortcut.Id, shortcut.Name, DescribeCustomWorkflow(shortcut),
                string.IsNullOrWhiteSpace(shortcut.Shortcut) ? "Sem atalho" : shortcut.Shortcut)
            {
                IsCustomShortcut = true,
                IconDataUrl = shortcut.IconDataUrl,
                VoicePhrasesDisplay = GetVoicePhrasesDisplay(shortcut.Id)
            };
            _commands.Add(row);
        }
    }

    private void RegisterConfiguredShortcuts(bool resetRegistrations = false, bool reportCustomFailures = true)
    {
        if (_hotkeys is null) return;
        if (_hotkeysPausedForSettings || _hotkeysPausedForSearch || _workflowRecording || _toolboxConfigurationOpen)
        {
            _hotkeys.UnregisterAll();
            return;
        }
        if (IsForegroundAppTemporarilyDisabled())
        {
            RegisterSessionControlShortcuts(resetRegistrations);
            return;
        }
        if (resetRegistrations) _hotkeys.UnregisterAll();
        foreach (var id in ShortcutIds)
        {
            if (_settings.DisabledCommands.Contains(id))
            {
                _hotkeys.Unregister(id);
                SetShortcutStatus(id, "Desativado", false);
                var row = _shortcutRows.FirstOrDefault(item => item.Id == id);
                if (row is not null) row.StatusBrush = new SolidColorBrush(Color.FromRgb(150, 155, 167));
                continue;
            }
            var value = GetShortcut(id);
            if (IsJeyAction(id) && string.IsNullOrWhiteSpace(value))
            {
                _hotkeys.Unregister(id);
                SetShortcutStatus(id, "Ativo por voz", true);
                continue;
            }
            if (!ShortcutParser.TryParse(value, out var binding, out var error))
            {
                SetShortcutStatus(id, error ?? "Atalho inválido.", false);
                continue;
            }
            if (HasShortcutConflict(value, id))
            {
                SetShortcutStatus(id, "Combinação duplicada em outro comando.", false);
                continue;
            }
            if (!_hotkeys.TryRegister(id, binding!, out error))
                SetShortcutStatus(id, error ?? "Atalho indisponível.", false);
            else
                SetShortcutStatus(id, "Ativo", true);
        }
        var scopeTarget = ApplicationWindowReader.ReadForeground()?.Handle ?? _previousWindow;
        foreach (var shortcut in _settings.CustomShortcuts)
        {
            if (_settings.DisabledCommands.Contains(shortcut.Id) || !IsWorkflowAvailableForWindow(shortcut, scopeTarget))
            { _hotkeys.Unregister(shortcut.Id); continue; }
            if (string.IsNullOrWhiteSpace(shortcut.Shortcut))
            {
                _hotkeys.Unregister(shortcut.Id);
                continue;
            }
            if (!ShortcutParser.TryParse(shortcut.Shortcut, out var binding, out _) || HasShortcutConflict(shortcut.Shortcut, shortcut.Id))
            {
                _hotkeys.Unregister(shortcut.Id);
                if (reportCustomFailures) SetStatus($"Atalho personalizado indisponível: {shortcut.Name}", false);
                continue;
            }
            if (!_hotkeys.TryRegister(shortcut.Id, binding!, out _) && reportCustomFailures)
                SetStatus($"Atalho personalizado indisponível: {shortcut.Name}", false);
        }
    }

    private bool IsForegroundAppTemporarilyDisabled()
    {
        if (_temporarilyDisabledProcessId == 0) return false;
        var foreground = _keyboard.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        GetWindowThreadProcessId(foreground, out var processId);
        return processId == _temporarilyDisabledProcessId;
    }

    private void RegisterSessionControlShortcuts(bool resetRegistrations = false)
    {
        if (_hotkeys is null) return;
        if (resetRegistrations) _hotkeys.UnregisterAll();
        foreach (var id in new[] { "disableJmdForApp", "enableJmdForApp" })
        {
            if (!ShortcutParser.TryParse(GetShortcut(id), out var binding, out _)) continue;
            _hotkeys.TryRegister(id, binding!, out _);
        }
        foreach (var shortcut in _settings.CustomShortcuts)
            _hotkeys.Unregister(shortcut.Id);
    }

    private void CheckForegroundAppHotkeyScope()
    {
        if (_temporarilyDisabledProcessId == 0 || IsForegroundAppTemporarilyDisabled()) return;
        var previousProcessName = GetProcessName(_temporarilyDisabledProcessId);
        _temporarilyDisabledProcessId = 0;
        if (!_hotkeysPausedForSettings && !_hotkeysPausedForSearch)
            RegisterConfiguredShortcuts(resetRegistrations: true, reportCustomFailures: false);
        Notify("Atalhos do JMD", $"Atalhos reativados ao sair de {previousProcessName}.", true, forceJmdNotification: true);
    }

    private void DisableJmdForForegroundApp()
    {
        var foreground = _keyboard.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            Notify("Atalhos do JMD", "Não foi possível identificar o aplicativo atual.", false, forceJmdNotification: true);
            return;
        }
        GetWindowThreadProcessId(foreground, out var processId);
        if (processId == 0 || processId == Environment.ProcessId)
        {
            Notify("Atalhos do JMD", "Não é possível pausar os atalhos enquanto o JMD está em primeiro plano.", false, forceJmdNotification: true);
            return;
        }
        if (_temporarilyDisabledProcessId == processId)
        {
            Notify("Atalhos do JMD", $"Já estão pausados em {GetProcessName(processId)}. Troque de aplicativo para reativá-los.", true, forceJmdNotification: true);
            return;
        }
        _temporarilyDisabledProcessId = processId;
        RegisterSessionControlShortcuts(resetRegistrations: true);
        Notify("Atalhos do JMD", $"Pausados em {GetProcessName(processId)}. Ctrl+Alt+1 reativa; ao trocar de aplicativo, eles voltam automaticamente.", true, forceJmdNotification: true);
    }

    private void EnableJmdForForegroundApp()
    {
        if (_temporarilyDisabledProcessId == 0)
        {
            Notify("Atalhos do JMD", "Os atalhos já estão habilitados.", true, forceJmdNotification: true);
            return;
        }
        _temporarilyDisabledProcessId = 0;
        if (!_hotkeysPausedForSettings && !_hotkeysPausedForSearch)
            RegisterConfiguredShortcuts(resetRegistrations: true, reportCustomFailures: false);
        Notify("Atalhos do JMD", "Atalhos reativados neste aplicativo.", true, forceJmdNotification: true);
    }

    private static string GetProcessName(uint processId)
    {
        try
        {
            return Process.GetProcessById((int)processId).ProcessName;
        }
        catch
        {
            return "aplicativo atual";
        }
    }

    private void PauseConfiguredShortcuts()
    {
        _hotkeysPausedForSettings = true;
        _hotkeysPausedForSearch = false;
        _hotkeys?.UnregisterAll();
    }

    private void HideToBackground()
    {
        CancelInlineShortcutEdit();
        if (_hotkeysPausedForSettings || _hotkeysPausedForSearch)
        {
            _hotkeysPausedForSettings = false;
            _hotkeysPausedForSearch = false;
            RegisterConfiguredShortcuts(resetRegistrations: true);
            RefreshCommandStatuses();
            RefreshShortcutStatuses();
        }
        Hide();
    }

    private void BuildSettingsPanel()
    {
        var existingStatuses = _shortcutRows.GroupBy(row => row.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (group.Last().Status, group.Last().StatusBrush), StringComparer.Ordinal);
        SettingsPanel.Children.Clear();
        _shortcutRows.Clear();
        _shortcutStatusLabels.Clear();
        _shortcutCards.Clear();
        _shortcutEditors.Clear();
        _shortcutSearchBox = null;
        _shortcutSearchEmptyState = null;
        AddManagementNavigation(SettingsPanel, workflowsSelected: false);
        SettingsPanel.Children.Add(new TextBlock
        {
            Text = "Combinações globais",
            Foreground = Brushes.White,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        SettingsPanel.Children.Add(new TextBlock
        {
            Text = "Clique no campo e pressione a nova combinação. Para ativar por voz, associe uma ou mais frases ao comando, uma por linha. Diga ‘Jey’ seguido de uma dessas frases.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 14)
        });

        _shortcutSearchBox = new TextBox
        {
            Height = 48,
            Padding = new Thickness(16, 12, 16, 12),
            FontSize = 15,
            Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)),
            CaretBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12),
            ToolTip = "Buscar por nome do comando, descrição, atalho ou frase de voz"
        };
        _shortcutSearchBox.TextChanged += ShortcutSearchBox_TextChanged;
        SettingsPanel.Children.Add(_shortcutSearchBox);
        _shortcutSearchEmptyState = new TextBlock
        {
            Text = "Nenhum comando corresponde à busca.",
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            FontSize = 12,
            Margin = new Thickness(2, 0, 2, 10),
            Visibility = Visibility.Collapsed
        };
        SettingsPanel.Children.Add(_shortcutSearchEmptyState);

        (string Id, string Name, string Description)[] configurableCommands =
        [
            ("palette", "Abrir paleta", "Exibe a lista de comandos e configurações."),
            ("about", "Abrir Sobre", "Abre a tela Sobre do JMD."),
            ("clipboard", "Formatar clipboard", "Transforma o texto copiado para SQL IN."),
            ("jsonPretty", "Formatar", "Identifica JSON ou XML e aplica indentação."),
            ("jsonCompact", "Compactar", "Identifica JSON ou XML e deixa o conteúdo em uma linha."),
            ("draftRestore", "Usar rascunho", "Guarda o conteúdo atual e recupera o último rascunho."),
            ("snippets", "Inserir texto salvo", "Busca pelo título e cola no aplicativo anterior."),
            ("draftSave", "Salvar rascunho", "Salva a seleção ou a linha do cursor e limpa o campo."),
            ("saveSnippet", "Salvar seleção como texto", "Copia a seleção atual e pede um título."),
            ("selection", "Substituir seleção", "Copia, transforma e cola a seleção atual."),
            ("upperCase", "UpperCase · Maiúsculas", "Transforma a seleção em maiúsculas."),
            ("lowerCase", "LowerCase · Minúsculas", "Transforma a seleção em minúsculas."),
            ("titleCase", "TitleCase · Título", "Capitaliza as palavras, exceto preposições."),
            ("todoCreate", "Criar tarefa", "Abre o cadastro de uma tarefa; a seleção atual vira a descrição."),
            ("todoAppendSelection", "Acrescentar seleção a uma tarefa", "Escolhe uma tarefa ativa e acrescenta a URL, o anexo ou o texto selecionado."),
            ("todoPanel", "Abrir painel de tarefas", "Mostra as tarefas em aberto no painel lateral."),
            ("todoPanelClose", "Fechar painel de tarefas", "Fecha o painel lateral de tarefas."),
            ("screenShare", "Ver tela do celular", "Abre a tela de um Android conectado e solicita autorização para transmitir."),
            ("desktopScreenShare", "Ver tela do computador no celular", "Transmite a tela principal para um Android conectado."),
            ("transcribe", "Transcrever", "Digita o que você disser após o comando; pausa de 3 segundos encerra."),
            ("applicationUsageReport", "Relatório de uso de aplicativos", "Mostra a linha do tempo de aplicativos, tempo ocioso, interações e áudio."),
            ("copyExplorerPaths", "Copiar caminhos do Explorer", "Copia os caminhos completos dos arquivos e pastas selecionados no Windows Explorer."),
            ("checkUpdates", "Verificar atualizações JMD", "Abre Sobre e consulta uma nova versão."),
            ("disableJmdForApp", "Desabilitar JMD neste aplicativo", "Suspende os outros atalhos enquanto este aplicativo estiver em primeiro plano."),
            ("enableJmdForApp", "Habilitar JMD neste aplicativo", "Reativa os atalhos do JMD imediatamente.")
        ];
        foreach (var command in configurableCommands.OrderBy(command => command.Name, StringComparer.CurrentCultureIgnoreCase))
            AddShortcutRow(command.Id, command.Name, command.Description);
        foreach (var command in SystemPowerCommandCatalog.All.OrderBy(command => command.Name, StringComparer.CurrentCultureIgnoreCase))
            AddShortcutRow(command.Id, command.Name, command.Description);

        SettingsPanel.Children.Add(new TextBlock
        {
            Text = "A pilha de rascunhos usa os atalhos configurados acima. Os rascunhos ficam disponíveis no Histórico.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
            FontSize = 12,
            Margin = new Thickness(2, 12, 2, 4)
        });


        var note = new TextBlock
        {
            Text = "Alt+J pode estar em uso por outro aplicativo. Se aparecer como indisponível, escolha outro atalho.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(235, 196, 119)),
            FontSize = 11,
            Margin = new Thickness(2, 12, 2, 0)
        };
        SettingsPanel.Children.Add(note);

        foreach (var row in _shortcutRows)
        {
            if (!existingStatuses.TryGetValue(row.Id, out var status)) continue;
            row.Status = status.Status;
            row.StatusBrush = status.StatusBrush;
        }
        FilterShortcutSettings();
        RefreshShortcutStatuses();
    }

    private void BuildWorkflowSettingsPanel()
    {
        var existingStatuses = _shortcutRows.GroupBy(row => row.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (group.Last().Status, group.Last().StatusBrush), StringComparer.Ordinal);
        WorkflowSettingsPanel.Children.Clear();
        _shortcutRows.Clear();
        _shortcutStatusLabels.Clear();
        _shortcutCards.Clear();
        _shortcutEditors.Clear();
        _shortcutSearchBox = null;
        _shortcutSearchEmptyState = null;
        AddManagementNavigation(WorkflowSettingsPanel, workflowsSelected: true);
        WorkflowSettingsPanel.Children.Add(new TextBlock
        {
            Text = "Workflows personalizados",
            Foreground = Brushes.White,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        WorkflowSettingsPanel.Children.Add(new TextBlock
        {
            Text = "Monte sequências de abertura, teclado e texto, com atalhos e frases de voz próprios.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 12)
        });
        var addCustomShortcut = new Button
        {
            Content = "+ Criar workflow",
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
            Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderThickness = new Thickness(0)
        };
        addCustomShortcut.Click += (_, _) =>
        {
            CreateCustomShortcutFromDialog();
            RebuildWorkflowSettingsPanelSafely();
        };
        WorkflowSettingsPanel.Children.Add(addCustomShortcut);

        var showWorkflowModels = new Button
        {
            Content = "Modelos",
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };
        showWorkflowModels.Click += (_, _) => ShowWorkflowModels();
        WorkflowSettingsPanel.Children.Add(showWorkflowModels);

        foreach (var customShortcut in _settings.CustomShortcuts.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var customCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(49, 52, 61)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var customRow = new Grid();
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            customRow.ColumnDefinitions.Add(new ColumnDefinition());
            customRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new System.Windows.Controls.Image
            {
                Source = WorkflowIconService.ToImageSource(customShortcut.IconDataUrl),
                Width = 44,
                Height = 44,
                Stretch = System.Windows.Media.Stretch.Uniform,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            customRow.Children.Add(icon);
            var customDetails = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            customDetails.Children.Add(new TextBlock
            {
                Text = customShortcut.Name,
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            customDetails.Children.Add(new TextBlock
            {
                Text = DescribeCustomWorkflow(customShortcut),
                Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = DescribeCustomWorkflow(customShortcut)
            });
            Grid.SetColumn(customDetails, 1);
            customRow.Children.Add(customDetails);
            var customActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            customActions.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(customShortcut.Shortcut) ? "Sem atalho" : customShortcut.Shortcut,
                    Foreground = new SolidColorBrush(Color.FromRgb(228, 231, 236)),
                    FontSize = 11
                }
            });
            var editCustomShortcut = new Button
            {
                Content = "Editar",
                Tag = customShortcut.Id,
                Padding = new Thickness(10, 5, 10, 5),
                Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            editCustomShortcut.Click += (_, _) =>
            {
                CreateCustomShortcutFromDialog(customShortcut);
                RebuildWorkflowSettingsPanelSafely();
            };
            var removeCustomShortcut = new Button
            {
                Content = "Remover",
                Tag = customShortcut,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(6, 0, 0, 0),
                Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            removeCustomShortcut.Click += RemoveCustomShortcut_Click;
            customActions.Children.Add(editCustomShortcut);
            customActions.Children.Add(removeCustomShortcut);
            Grid.SetColumn(customActions, 2);
            customRow.Children.Add(customActions);
            customCard.Child = customRow;
            WorkflowSettingsPanel.Children.Add(customCard);
        }

        WorkflowSettingsPanel.Children.Add(new TextBlock
        {
            Text = "Variáveis globais",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 6)
        });
        var manageVariables = new Button
        {
            Content = $"Gerenciar variáveis ({_settings.WorkflowVariables.Count})",
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Padding = new Thickness(12, 8, 12, 8),
            Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };
        manageVariables.Click += (_, _) => ManageWorkflowVariables();
        WorkflowSettingsPanel.Children.Add(manageVariables);

        foreach (var row in _shortcutRows)
        {
            if (!existingStatuses.TryGetValue(row.Id, out var status)) continue;
            row.Status = status.Status;
            row.StatusBrush = status.StatusBrush;
        }
        RefreshShortcutStatuses();
    }

    private void RebuildWorkflowSettingsPanelSafely()
    {
        try { BuildWorkflowSettingsPanel(); }
        catch (Exception exception)
        {
            CriticalErrorLog.Write("Atualizar lista de workflows personalizados", exception);
            SetStatus($"O workflow foi salvo, mas a lista não pôde ser atualizada: {exception.Message}", false);
        }
    }

    private void ShowWorkflowModels()
    {
        var window = new Window
        {
            Title = "Modelos de workflow",
            Width = 430,
            Height = 230,
            MinWidth = 380,
            MinHeight = 190,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None,
            Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            Topmost = true
        };
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18)
        };
        window.Content = border;
        var layout = new DockPanel();
        border.Child = layout;
        var close = new Button { Content = "Fechar", Padding = new Thickness(12, 7, 12, 7), HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        close.Click += (_, _) => window.Close();
        DockPanel.SetDock(close, Dock.Bottom);
        layout.Children.Add(close);
        var content = new StackPanel();
        layout.Children.Add(content);
        var heading = new TextBlock { Text = "Modelos de exemplo", Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        WindowDragBehavior.Attach(window, heading);
        content.Children.Add(heading);
        var versionModel = new Button
        {
            Content = "Mostrar versão do JMD",
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
            Padding = new Thickness(12, 10, 12, 10),
            Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };
        versionModel.Click += (_, _) =>
        {
            window.Close();
            CreateCustomShortcutFromDialog(template: CreateJmdVersionWorkflowExample(), templatePhrases: ["mostrar versão do JMD"]);
        };
        content.Children.Add(versionModel);
        content.Children.Add(new TextBlock { Text = "Abre Sobre, lê a versão, mostra uma notificação e fala o número.", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 7, 2, 0) });
        window.ShowDialog();
    }

    private static CustomShortcutEntry CreateJmdVersionWorkflowExample()
        => new()
        {
            Name = JmdVersionWorkflowExample.Name,
            Shortcut = string.Empty,
            FocusIfAlreadyOpen = true,
            AllowJmdroidExecution = false,
            Steps = JmdVersionWorkflowExample.CreateSteps(Environment.ProcessPath ?? "JMD.exe").Select(step => new CustomWorkflowStep
            {
                Id = step.Id,
                Action = step.Action,
                Value = step.Value,
                VariableName = step.VariableName,
                ControlCondition = step.ControlCondition,
                ExpectedControlValue = step.ExpectedControlValue,
                UseExplicitControlTargets = step.UseExplicitControlTargets,
                TrueTargetStepId = step.TrueTargetStepId,
                FalseTargetStepId = step.FalseTargetStepId,
                JumpTargetStepId = step.JumpTargetStepId,
                TimeoutMilliseconds = step.TimeoutMilliseconds
            }).ToList()
        };

    private void AddManagementNavigation(StackPanel panel, bool workflowsSelected)
    {
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var shortcutButton = new Button
        {
            Content = "Atalhos",
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 0, 6, 0),
            Background = new SolidColorBrush(workflowsSelected ? Color.FromRgb(48, 52, 62) : Color.FromRgb(180, 243, 106)),
            Foreground = workflowsSelected ? Brushes.White : new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderThickness = new Thickness(0)
        };
        shortcutButton.Click += (_, _) => ShowShortcutSettings();
        var workflowButton = new Button
        {
            Content = "Workflows personalizados",
            Padding = new Thickness(12, 7, 12, 7),
            Background = new SolidColorBrush(workflowsSelected ? Color.FromRgb(180, 243, 106) : Color.FromRgb(48, 52, 62)),
            Foreground = workflowsSelected ? new SolidColorBrush(Color.FromRgb(23, 25, 31)) : Brushes.White,
            BorderThickness = new Thickness(0)
        };
        workflowButton.Click += (_, _) => ShowWorkflowSettingsPage();
        navigation.Children.Add(shortcutButton);
        navigation.Children.Add(workflowButton);
        panel.Children.Add(navigation);
    }

    private void ConfigureDefaultVoiceCommands()
    {
        var defaults = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["about"] = ["abrir sobre", "abrir tela sobre"],
            ["checkUpdates"] = ["verificar atualizações", "verificar atualização", "atualizar jmd"],
            ["transcribe"] = ["transcrever"],
            ["todoCreate"] = ["criar tarefa"],
            ["todoPanel"] = ["abrir tarefas", "abrir painel de tarefas"],
            ["todoPanelClose"] = ["fechar tarefas", "fechar painel de tarefas"],
            ["screenShare"] = ["ver tela do celular", "compartilhar tela do celular", "espelhar tela do celular"],
            ["desktopScreenShare"] = ["ver tela do computador", "ver tela do desktop", "compartilhar tela do computador"]
        };
        foreach (var command in SystemPowerCommandCatalog.All)
            defaults[command.Id] = command.VoicePhrases.ToArray();
        var changed = false;
        foreach (var (commandId, phrases) in defaults)
        {
            if (_settings.VoicePhrases.TryGetValue(commandId, out var configured) && configured.Count > 0) continue;
            var existing = _settings.VoicePhrases.Where(pair => pair.Key != commandId).SelectMany(pair => pair.Value);
            _settings.VoicePhrases[commandId] = phrases
                .Where(phrase => !VoicePhrasePolicy.ConflictsWith([phrase], existing))
                .ToList();
            changed = true;
        }
        if (!changed) return;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"As frases padrão do Jey não puderam ser salvas: {exception.Message}", false);
        }
    }

    private void AddShortcutRow(string id, string name, string description, StackPanel? target = null)
    {
        var row = new ShortcutRow(id, name, description, GetShortcut(id), !_settings.DisabledCommands.Contains(id));
        _shortcutRows.Add(row);
        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(49, 52, 61)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 8)
        };
        _shortcutCards[id] = card;
        var content = new StackPanel();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        var labels = new StackPanel();
        labels.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 13 });
        labels.Children.Add(new TextBlock { Text = description, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 11, Margin = new Thickness(0, 4, 8, 0), TextWrapping = TextWrapping.Wrap });
        var statusLabel = new TextBlock { Text = row.Status, Name = "ShortcutStatus", Tag = row.Id, Foreground = row.StatusBrush, FontSize = 10, Margin = new Thickness(0, 6, 0, 0) };
        _shortcutStatusLabels[row.Id] = statusLabel;
        labels.Children.Add(statusLabel);
        grid.Children.Add(labels);

        var editor = new TextBox
        {
            Text = row.Shortcut,
            Tag = row,
            Height = 36,
            Padding = new Thickness(9, 7, 9, 6),
            FontSize = 12,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(65, 70, 81)),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Foque o campo e pressione a combinação desejada"
        };
        _shortcutEditors[id] = editor;
        Grid.SetColumn(editor, 1);
        editor.PreviewKeyDown += ShortcutEditor_PreviewKeyDown;
        grid.Children.Add(editor);
        var enabledToggle = new CheckBox
        {
            Content = "Ativo",
            IsChecked = row.Enabled,
            Tag = row,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        enabledToggle.Checked += ShortcutEnabled_Changed;
        enabledToggle.Unchecked += ShortcutEnabled_Changed;
        Grid.SetColumn(enabledToggle, 2);
        grid.Children.Add(enabledToggle);
        if (id is "clipboard" or "selection" or "snippets" or "saveSnippet")
        {
            var toolsButton = new Button
            {
                Content = "\uE713",
                FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                Tag = id,
                Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
                Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)),
                BorderThickness = new Thickness(0),
                ToolTip = id is "clipboard" or "selection" ? "Abrir ferramentas SQL IN" : "Abrir textos salvos",
                VerticalAlignment = VerticalAlignment.Center
            };
            toolsButton.Click += ShortcutToolsButton_Click;
            Grid.SetColumn(toolsButton, 3);
            grid.Children.Add(toolsButton);
        }
        content.Children.Add(grid);
        content.Children.Add(new TextBlock
        {
            Text = "Frases de voz (uma por linha)",
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            FontSize = 10,
            Margin = new Thickness(0, 10, 0, 4)
        });
        var voicePhrasesEditor = new TextBox
        {
            Text = GetVoicePhrasesText(id),
            Tag = id,
            MinHeight = 48,
            MaxHeight = 96,
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(65, 70, 81)),
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = "Digite uma frase por linha; deixe em branco para não associar frases de voz."
        };
        voicePhrasesEditor.TextChanged += VoicePhrasesEditor_TextChanged;
        content.Children.Add(voicePhrasesEditor);
        card.Child = content;
        (target ?? SettingsPanel).Children.Add(card);
    }

    private void ShortcutSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        => FilterShortcutSettings();

    private void FilterShortcutSettings()
    {
        var query = _shortcutSearchBox?.Text.Trim() ?? string.Empty;
        var visibleCount = 0;
        foreach (var row in _shortcutRows)
        {
            var matches = query.Length == 0 ||
                row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                row.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                row.Shortcut.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                GetVoicePhrasesText(row.Id).Contains(query, StringComparison.CurrentCultureIgnoreCase);
            if (_shortcutCards.TryGetValue(row.Id, out var card))
                card.Visibility = matches ? Visibility.Visible : Visibility.Collapsed;
            if (matches) visibleCount++;
        }
        if (_shortcutSearchEmptyState is not null)
            _shortcutSearchEmptyState.Visibility = visibleCount == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private string GetVoicePhrasesText(string commandId)
        => _settings.VoicePhrases.TryGetValue(commandId, out var phrases)
            ? string.Join(Environment.NewLine, phrases.Where(phrase => !string.IsNullOrWhiteSpace(phrase)))
            : string.Empty;

    private string GetVoicePhrasesDisplay(string commandId)
    {
        if (!_settings.VoicePhrases.TryGetValue(commandId, out var phrases)) return string.Empty;
        var display = string.Join(" · ", phrases.Where(phrase => !string.IsNullOrWhiteSpace(phrase)));
        return display.Length == 0 ? string.Empty : $"Jey: {display}";
    }

    private void VoicePhrasesEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { Tag: string commandId } editor) return;
        var phrases = editor.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(phrase => !string.IsNullOrWhiteSpace(phrase))
            .ToList();
        var existing = _settings.VoicePhrases.Where(pair => pair.Key != commandId).SelectMany(pair => pair.Value);
        if (VoicePhrasePolicy.HasDuplicate(phrases) || VoicePhrasePolicy.ConflictsWith(phrases, existing))
        {
            SetStatus("Essa frase do Jey já está associada a outro comando. Use uma frase diferente.", false);
            editor.Text = GetVoicePhrasesText(commandId);
            editor.CaretIndex = editor.Text.Length;
            return;
        }
        _settings.VoicePhrases[commandId] = phrases;
        FilterShortcutSettings();
        UpdateVoiceCommandPhrases();
        var command = _commands.FirstOrDefault(item => item.Id == commandId);
        if (command is not null) command.VoicePhrasesDisplay = GetVoicePhrasesDisplay(commandId);
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar as frases de voz: {exception.Message}", false);
        }
    }

    private void CustomVoicePhrasesEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { Tag: string commandId } editor) return;
        var phrases = ParseVoicePhrases(editor.Text);
        var existing = _settings.VoicePhrases.Where(pair => pair.Key != commandId).SelectMany(pair => pair.Value);
        if (!VoicePhrasePolicy.HasDuplicate(phrases) && !VoicePhrasePolicy.ConflictsWith(phrases, existing)) return;
        SetStatus("Essa frase do Jey já está associada a outro comando. Use uma frase diferente.", false);
        editor.Text = GetVoicePhrasesText(commandId);
        editor.CaretIndex = editor.Text.Length;
    }

    private VoiceCommandMatch? FindVoiceCommand(string? transcript)
    {
        if (NormalizeVoicePhrase(transcript).Length == 0) return null;

        VoiceCommandMatch? matchedCommand = null;
        foreach (var commandId in ShortcutIds.Concat(_settings.CustomShortcuts.Select(shortcut => shortcut.Id)))
        {
            if (_settings.DisabledCommands.Contains(commandId) ||
                !_settings.VoicePhrases.TryGetValue(commandId, out var phrases))
                continue;

            var phraseMatch = phrases.Select(phrase =>
            {
                if (VoicePhrasePolicy.TryMatchTemplate(phrase, transcript, out var captured)) return captured;
                var exact = VoicePhrasePolicy.Matches(phrase, transcript) ||
                    commandId == "transcribe" && VoicePhrasePolicy.StartsWith(phrase, transcript);
                return exact ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
            }).FirstOrDefault(captured => captured is not null);
            if (phraseMatch is null) continue;
            if (matchedCommand is not null)
            {
                SetStatus("Essa frase está associada a mais de um comando. Deixe-a em apenas um comando para usá-la por voz.", false);
                return null;
            }
            var matchedPhrase = phrases.FirstOrDefault(phrase =>
                VoicePhrasePolicy.TryMatchTemplate(phrase, transcript, out _) ||
                VoicePhrasePolicy.Matches(phrase, transcript) ||
                commandId == "transcribe" && VoicePhrasePolicy.StartsWith(phrase, transcript)) ?? string.Empty;
            matchedCommand = new VoiceCommandMatch(commandId, phraseMatch, matchedPhrase);
        }
        return matchedCommand;
    }

    private string[] GetEnabledVoiceCommandPhrases()
        => _settings.VoicePhrases
            .Where(pair => !_settings.DisabledCommands.Contains(pair.Key))
            .SelectMany(pair => pair.Value)
            .Where(phrase => !string.IsNullOrWhiteSpace(phrase))
            .ToArray();

    private VoiceCommandMatch? FindTypedWorkflowMatch(string? input)
    {
        VoiceCommandMatch? result = null;
        foreach (var shortcut in _settings.CustomShortcuts)
        {
            if (_settings.DisabledCommands.Contains(shortcut.Id) || !_settings.VoicePhrases.TryGetValue(shortcut.Id, out var phrases)) continue;
            foreach (var phrase in phrases)
            {
                if (!VoicePhrasePolicy.TryMatchTemplate(phrase, input, out var variables)) continue;
                if (result is not null) return null;
                result = new VoiceCommandMatch(shortcut.Id, variables, phrase);
            }
        }
        return result;
    }

    private void UpdateVoiceCommandPhrases()
        => _voiceWakeWord?.SetVoiceCommandPhrases(GetEnabledVoiceCommandPhrases());

    private static string NormalizeVoicePhrase(string? phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return string.Empty;
        return VoicePhrasePolicy.Normalize(phrase);
    }

    private string GetVoiceCommandName(string commandId)
        => _commands.FirstOrDefault(command => command.Id == commandId)?.Name
           ?? _settings.CustomShortcuts.FirstOrDefault(shortcut => shortcut.Id == commandId)?.Name
           ?? commandId;

    private static TextBox CreateSettingsTextBox(string text, double height, bool multiline = false)
        => new()
        {
            Text = text,
            Height = height,
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(65, 70, 81)),
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            AcceptsReturn = multiline,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };

    private static List<string> ParseVoicePhrases(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(phrase => !string.IsNullOrWhiteSpace(phrase)).ToList();

    private static bool IsValidCustomTarget(string target)
        => WorkflowCommandLinePolicy.IsValidTarget(target);

    private static bool IsWorkflowLaunchAction(string? action)
        => action is "Open" or "OpenProgram" or "OpenUrl";

    private bool HasShortcutConflict(string shortcutText, string? exceptId)
    {
        if (!ShortcutParser.TryParse(shortcutText, out var candidate, out _)) return false;
        var values = _settings.Shortcuts.Where(pair => pair.Key != exceptId).Select(pair => pair.Value)
            .Concat(_settings.CustomShortcuts.Where(entry => entry.Id != exceptId).Select(entry => entry.Shortcut));
        return values.Any(value => ShortcutParser.TryParse(value, out var existing, out _) && existing == candidate);
    }

    private void CustomShortcutCapture_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox editor) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((key is Key.Back or Key.Delete) && Keyboard.Modifiers == ModifierKeys.None)
        {
            editor.Clear();
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (IsKeyDown(VkLWin) || IsKeyDown(VkRWin)) modifiers |= ShortcutModifiers.Windows;
        if (modifiers == ShortcutModifiers.None)
        {
            SetStatus("Inclua Ctrl, Alt, Shift ou Win na combinação.", false);
            return;
        }
        editor.Text = new ShortcutBinding(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
    }

    private async void CreateCustomShortcutFromDialog(CustomShortcutEntry? existing = null, CustomShortcutEntry? template = null,
        IEnumerable<string>? templatePhrases = null, bool startRecording = false)
        => await EditCustomShortcutAsync(existing, template, templatePhrases, startRecording);

    private async Task<CustomShortcutEntry?> EditCustomShortcutAsync(CustomShortcutEntry? existing = null, CustomShortcutEntry? template = null,
        IEnumerable<string>? templatePhrases = null, bool startRecording = false, string? applicationKey = null,
        string? applicationName = null, IntPtr sourceWindow = default)
    {
        if (sourceWindow != IntPtr.Zero) _previousWindow = sourceWindow;
        var initialTarget = existing is null && template is null && applicationKey is null ? await CaptureSelectedWorkflowTargetAsync() : null;
        var previousApplicationKey = existing?.ApplicationKey ?? "";
        var previousApplicationName = existing?.ApplicationName ?? "";
        (string Name, string Target, string Shortcut, bool FocusIfAlreadyOpen, bool AllowJmdroidExecution, string? IconTarget, string? IconDataUrl, List<CustomWorkflowStep> Steps)? previous = existing is null
            ? null : (existing.Name, existing.Target, existing.Shortcut, existing.FocusIfAlreadyOpen,
                existing.AllowJmdroidExecution,
                existing.IconTarget, existing.IconDataUrl,
                existing.Steps.Select(step => step.Clone()).ToList());
        var previousPhrases = existing is not null && _settings.VoicePhrases.TryGetValue(existing.Id, out var savedPhrases)
            ? savedPhrases.ToList() : templatePhrases?.ToList() ?? [];
        var dialog = new CustomShortcutEditorWindow(existing, previousPhrases,
            _settings.WorkflowVariables.Select(variable => variable.Name),
            draft => ValidateCustomWorkflowDraft(draft, existing?.Id),
            draft => RunCustomWorkflowAsync(new CustomShortcutEntry
            {
                Id = existing?.Id ?? $"custom:test:{Guid.NewGuid():N}",
                Name = draft.CommandName.Length > 0 ? draft.CommandName : "Teste do workflow",
                Target = draft.Steps.FirstOrDefault(step => IsWorkflowLaunchAction(step.Action))?.Value ?? string.Empty,
                Shortcut = draft.Shortcut,
                FocusIfAlreadyOpen = draft.FocusIfAlreadyOpen,
                ApplicationKey = draft.WorkflowApplicationKey, ApplicationName = draft.WorkflowApplicationName,
                Steps = draft.Steps
            }, isTestExecution: true, execution: draft.TestExecution), initialTarget, template,
            _commands.Where(command => IsWorkflowInvokableJmdCommand(command.Id))
                .Select(command => (command.Name, command.Id)),
            _settings.CustomShortcuts.Where(workflow => workflow.Id != existing?.Id)
                .Select(workflow => (workflow.Name, workflow.Id)), applicationKey, applicationName);
        dialog.InitialWindowHandle = _previousWindow;
        dialog.Components = _settings.CustomShortcuts.Where(workflow => workflow.IsComponent && workflow.Id != existing?.Id)
            .Select(workflow => new WorkflowComponentOption(workflow.Name, workflow.Id, WorkflowEditingPolicy.Inputs(workflow.Steps))).ToArray();
        dialog.KnownVariableNames = _settings.WorkflowVariables.Select(variable => variable.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        dialog.SaveComponent = SaveWorkflowComponent;
        dialog.RecordOnOpen = startRecording;
        var ownerWasVisibleBeforeDesktopMode = false;
        dialog.DesktopModeChanged += active =>
        {
            if (active) { ownerWasVisibleBeforeDesktopMode = IsVisible; Hide(); }
            else if (ownerWasVisibleBeforeDesktopMode && !_closingForExit) Show();
        };
        dialog.RecordingStateChanged += recording =>
        {
            _workflowRecording = recording;
            RegisterConfiguredShortcuts(resetRegistrations: true, reportCustomFailures: false);
        };
        dialog.Owner = this;
        PrepareWindowForCaptureExclusion(dialog);
        _showingDialog = true;
        bool accepted;
        try { accepted = await dialog.ShowEditorDialogAsync(); }
        finally { _showingDialog = false; }
        if (!accepted) return null;

        var name = dialog.CommandName;
        var steps = dialog.Steps;
        var target = steps.FirstOrDefault(step => IsWorkflowLaunchAction(step.Action))?.Value ?? string.Empty;
        var shortcutText = dialog.Shortcut;
        var focusIfAlreadyOpen = dialog.FocusIfAlreadyOpen;
        var allowJmdroidExecution = !dialog.BlockJmdroidExecution;
        var phrases = dialog.VoicePhrases.ToList();
        var error = ValidateCustomWorkflowDraft(dialog, existing?.Id);
        if (error is not null)
        {
            Notify("JMD", error, false);
            return null;
        }

        var selectedIcon = dialog.WorkflowIconDataUrl;

        var entry = existing ?? new CustomShortcutEntry();
        var wasComponent = entry.IsComponent;
        entry.IsComponent = dialog.IsComponent;
        entry.ApplicationKey = dialog.WorkflowApplicationKey;
        entry.ApplicationName = dialog.WorkflowApplicationName;
        entry.Name = name;
        entry.Target = target;
        entry.Steps = steps;
        entry.Shortcut = shortcutText;
        entry.FocusIfAlreadyOpen = focusIfAlreadyOpen;
        entry.AllowJmdroidExecution = allowJmdroidExecution;
        entry.IconTarget = "jmd:workflow";
        entry.IconDataUrl = selectedIcon;
        if (existing is null) _settings.CustomShortcuts.Add(entry);
        _settings.VoicePhrases[entry.Id] = phrases;
        var settingsPersisted = false;
        try
        {
            _settingsStore.Save(_settings);
            settingsPersisted = true;
            var oldRow = _commands.FirstOrDefault(command => command.Id == entry.Id);
            if (oldRow is not null) _commands.Remove(oldRow);
            _commands.Add(new CommandRow(entry.Id, entry.Name, DescribeCustomWorkflow(entry),
                string.IsNullOrWhiteSpace(entry.Shortcut) ? "Sem atalho" : entry.Shortcut)
            {
                IsCustomShortcut = true,
                IconDataUrl = entry.IconDataUrl,
                VoicePhrasesDisplay = GetVoicePhrasesDisplay(entry.Id)
            });
            if (_hotkeys is not null)
            {
                _hotkeys.Unregister(entry.Id);
                if (!string.IsNullOrWhiteSpace(entry.Shortcut) && ShortcutParser.TryParse(entry.Shortcut, out var binding, out _) &&
                    !_settings.DisabledCommands.Contains(entry.Id) && IsWorkflowAvailableForWindow(entry, _previousWindow))
                    _hotkeys.TryRegister(entry.Id, binding!, out _);
            }
            _commandView?.Refresh();
            Notify("JMD", $"Atalho personalizado {(existing is null ? "criado" : "atualizado")}: {name}.", true);
        }
        catch (Exception exception)
        {
            CriticalErrorLog.Write("Salvar workflow personalizado", exception);
            if (!settingsPersisted && existing is null)
            {
                _settings.CustomShortcuts.Remove(entry);
                _settings.VoicePhrases.Remove(entry.Id);
            }
            else if (!settingsPersisted && previous is not null)
            {
                entry.IsComponent = wasComponent;
                entry.ApplicationKey = previousApplicationKey;
                entry.ApplicationName = previousApplicationName;
                entry.Name = previous.Value.Name;
                entry.Target = previous.Value.Target;
                entry.Shortcut = previous.Value.Shortcut;
                entry.FocusIfAlreadyOpen = previous.Value.FocusIfAlreadyOpen;
                entry.AllowJmdroidExecution = previous.Value.AllowJmdroidExecution;
                entry.IconTarget = previous.Value.IconTarget;
                entry.IconDataUrl = previous.Value.IconDataUrl;
                entry.Steps = previous.Value.Steps;
                _settings.VoicePhrases[entry.Id] = previousPhrases;
            }
            SetStatus(settingsPersisted
                ? $"O workflow foi salvo, mas a tela não foi atualizada corretamente: {exception.Message}"
                : $"Não foi possível salvar o atalho: {exception.Message}", false);
        }
        try { UpdateVoiceCommandPhrases(); }
        catch (Exception exception)
        {
            CriticalErrorLog.Write("Atualizar frases de voz após salvar workflow", exception);
            SetStatus($"O workflow foi salvo, mas as frases de voz não foram atualizadas: {exception.Message}", false);
        }
        _applicationToolbox?.Invalidate();
        return settingsPersisted ? entry : null;
    }

    private async Task<string?> CaptureSelectedWorkflowTargetAsync()
    {
        var sourceWindow = _previousWindow;
        if (sourceWindow == IntPtr.Zero || _keyboard.GetForegroundWindow() != sourceWindow ||
            !await _keyboard.WaitForModifiersReleasedAsync() || _keyboard.GetForegroundWindow() != sourceWindow)
            return null;

        var previousClipboard = _clipboard.TryGetRichContent();
        var sequenceBeforeCopy = _clipboard.SequenceNumber;
        if (!_keyboard.SendCopy()) return null;

        for (var attempt = 0; attempt < 24 && _clipboard.SequenceNumber == sequenceBeforeCopy; attempt++)
            await Task.Delay(25);

        string? selectedTarget = null;
        if (_clipboard.SequenceNumber != sequenceBeforeCopy)
        {
            var copiedText = _clipboard.TryGetRichContent()?.Text?.Trim();
            if (IsSelectedWorkflowTarget(copiedText))
                selectedTarget = copiedText;
            else
            {
                try
                {
                    if (System.Windows.Clipboard.ContainsFileDropList())
                        selectedTarget = System.Windows.Clipboard.GetFileDropList().Cast<string>()
                            .FirstOrDefault(IsSelectedWorkflowTarget);
                }
                catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException)
                {
                    // Clipboard file drops are optional; use a valid copied text target when available.
                }
            }
        }

        if (previousClipboard is not null) _clipboard.TrySetRichContent(previousClipboard);
        return selectedTarget;
    }

    private static bool IsSelectedWorkflowTarget(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        value = value.Trim();
        if (WorkflowLaunchTargetPolicy.IsUrlTarget(value))
            return WorkflowLaunchTargetPolicy.IsValidUrlTarget(value);
        if (!WorkflowCommandLinePolicy.TryParse(value, out var executable, out _)) return false;

        var extension = Path.GetExtension(executable);
        return File.Exists(executable) || extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".com", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
    }

    private string? ValidateCustomWorkflowDraft(CustomShortcutEditorWindow dialog, string? exceptId)
        => ValidateWorkflowSteps(dialog.Steps, dialog.CommandName, dialog.Shortcut, dialog.VoicePhrases, exceptId,
            dialog.TestExecution?.Variables.Keys, dialog.TestExecution is not null);

    private string? ValidateWorkflowSteps(List<CustomWorkflowStep> steps, string commandName, string shortcutText,
        string[] phrases, string? exceptId, IEnumerable<string>? testInputs = null, bool isTest = false)
    {
        if (commandName.Length == 0 && !isTest) return "Informe o nome do workflow.";
        if (steps.Count == 0) return "Adicione ao menos uma etapa ao workflow.";
        if (steps.Where(step => !step.Disabled).Any(step => step.DelayMilliseconds is < 0 or > 60000)) return "A pausa após cada etapa deve ficar entre 0 e 60000 ms.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Open" && !IsValidCustomTarget(step.Value))) return "Informe um caminho de programa ou uma URL http/https válida em cada etapa de abertura.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "OpenProgram" && !WorkflowLaunchTargetPolicy.IsValidProgramTarget(step.Value))) return "Informe um programa válido, sem inserir um endereço URL nessa etapa.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "OpenUrl" && !WorkflowLaunchTargetPolicy.IsValidUrlTarget(step.Value))) return "Informe um endereço http:// ou https:// válido nessa etapa.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Key" && !TryGetWorkflowKey(step.Value, out _))) return "Informe uma tecla válida, como Tab, Enter, Escape ou F1.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Key" && !WorkflowRepeatPolicy.IsValidCount(step.RepeatCount))) return $"A repetição da tecla deve ficar entre {WorkflowRepeatPolicy.MinimumCount} e {WorkflowRepeatPolicy.MaximumCount} vezes.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Shortcut" && !ShortcutParser.TryParse(step.Value, out _, out _))) return "Informe um atalho válido, como Ctrl+L ou Ctrl+Shift+Tab.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action is "ClickControl" or "SetControlValue" && !WorkflowControlIdentifierPolicy.TryParse(step.Value, out _))) return "Informe o ID ou nome acessível do controle.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Type" && string.IsNullOrEmpty(step.Value))) return "Informe o texto a digitar em cada etapa de texto.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Speak" && string.IsNullOrWhiteSpace(step.Value))) return "Informe o texto que o Jey deve falar.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Wait" && (!int.TryParse(step.Value, out var milliseconds) || milliseconds is < 1 or > 60000))) return "A etapa de espera deve ter entre 1 e 60000 ms.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "ListenVoice" && !WorkflowVoiceCapturePolicy.IsValidTimeout(step.TimeoutMilliseconds)))
            return $"O tempo limite da escuta por voz deve ficar entre {WorkflowVoiceCapturePolicy.MinimumTimeoutMilliseconds} e {WorkflowVoiceCapturePolicy.MaximumTimeoutMilliseconds} ms.";
        if (steps.Where(step => !step.Disabled).Any(step => ((step.Action is "Focus" or "WaitControl") && !WorkflowControlIdentifierPolicy.TryParse(step.Value, out _)) ||
            (step.Action == "IfControl" && (!Enum.TryParse<WorkflowControlCondition>(step.ControlCondition, true, out var parsedCondition) ||
                (parsedCondition is not (WorkflowControlCondition.WindowVisible or WorkflowControlCondition.WindowActive) && !WorkflowControlIdentifierPolicy.TryParse(step.Value, out _))))))
            return "Informe um controle usando id:AutomationId ou name:nome acessível.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "WaitWindow" && string.IsNullOrWhiteSpace(WorkflowWindowTargetPolicy.Parse(step.Value).Value)))
            return "Informe parte do título da janela ou process:nome-do-processo.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action is "WaitWindow" or "WaitControl" && !WorkflowTimeoutPolicy.IsValid(step.TimeoutMilliseconds)))
            return "O tempo limite para localizar janela ou controle deve ficar entre 100 e 120000 ms.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "ReadControl" &&
            (!WorkflowControlIdentifierPolicy.TryParse(step.Value, out _) || !Regex.IsMatch(step.VariableName, "^[A-Za-z][A-Za-z0-9_]{0,39}$"))))
            return "Informe o controle a ler e uma variável para guardar o texto.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Notify" && string.IsNullOrWhiteSpace(step.Value)))
            return "Informe a mensagem da notificação.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "IfControl" &&
            (!Enum.TryParse<WorkflowControlCondition>(step.ControlCondition, true, out var condition) ||
             !Enum.IsDefined(condition) || step.SkipStepsWhenFalse is < 0 or > 100)))
            return "Configure uma condição válida e um número de etapas a pular entre 0 e 100.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "IfVariable" &&
            (!Enum.TryParse<WorkflowVariableCondition>(step.ControlCondition, true, out var condition) ||
             !Enum.IsDefined(condition) || step.SkipStepsWhenFalse is < 0 or > 100)))
            return "Configure uma condição de variável válida e um número de etapas a pular entre 0 e 100.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "JmdCommand" &&
            (!WorkflowJmdCommandPolicy.IsSupported(step.Value) ||
             WorkflowJmdCommandPolicy.CapturesResult(step.Value) && !Regex.IsMatch(step.VariableName, "^[A-Za-z][A-Za-z0-9_]{0,39}$"))))
            return "Escolha uma ação válida do JMD e informe a variável que receberá o resultado da consulta de atualizações.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "RunCommand" && !IsWorkflowInvokableJmdCommand(step.Value)))
            return "Escolha um comando do JMD disponível para workflows.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "CallWorkflow" &&
            (step.Value == exceptId || !_settings.CustomShortcuts.Any(workflow => workflow.Id == step.Value))))
            return "Escolha outro workflow existente para chamar.";
        foreach (var step in steps.Where(step => !step.Disabled && step.Action == "CallWorkflow"))
        {
            if (!WorkflowCallMappingPolicy.TryParse(step.InputMappings, out _) ||
                !WorkflowCallMappingPolicy.TryParse(step.OutputMappings, out var outputMappings) ||
                outputMappings.Any(mapping => !Regex.IsMatch(mapping.Source, "^[A-Za-z][A-Za-z0-9_]{0,39}$")))
                return "Confira os mapeamentos. Use uma associação por linha no formato nome=valor.";
        }
        if (steps.Select(step => step.Id).Distinct(StringComparer.Ordinal).Count() != steps.Count)
            return "Cada etapa precisa de um identificador único.";
        var stepIndexesById = steps.Select((step, index) => (step.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);
        foreach (var (step, index) in steps.Select((step, index) => (step, index)))
        {
            if (step.Disabled) continue;
            var targets = (step.Action is "IfControl" or "IfVariable") && step.UseExplicitControlTargets
                ? new[] { step.TrueTargetStepId, step.FalseTargetStepId }
                : step.Action == "Jump" ? new[] { step.JumpTargetStepId } : [];
            foreach (var targetId in targets.Where(id => !string.IsNullOrWhiteSpace(id)))
                if (!stepIndexesById.TryGetValue(targetId, out var targetIndex) || targetIndex <= index)
                    return "Cada ramificação deve apontar para uma etapa existente que venha depois dela. Reordene as etapas ou ajuste o destino.";
            if (step.Action == "Jump" && string.IsNullOrWhiteSpace(step.JumpTargetStepId))
                return "Escolha a etapa de destino para o desvio.";
        }
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "Click" &&
            (!WorkflowRelativePoint.TryParse(step.Value, out _) || !WorkflowMouseActionPolicy.TryParse(step.MouseAction, out _))))
            return "Use uma posição relativa válida (ex.: 0.42,0.68) e uma ação de mouse disponível.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action is "PrepareWindow" or "ResizeWindow" or "ReadScreenText" && !WorkflowWindowBoundsPolicy.TryParse(step.WindowBounds, out _)))
            return "Informe X,Y,largura,altura em pixels para redimensionar a janela (ex.: 100,100,1280,720). A largura e a altura devem ser positivas.";
        if (steps.Where(step => !step.Disabled).Any(step => !WorkflowStepActionPolicy.IsSupported(step.Action)))
            return "O workflow contém uma etapa desconhecida.";
        if (!WorkflowEditingPolicy.TryLoopPairs(steps, out _, out var loopError)) return loopError;
        if (steps.Where(step => !step.Disabled).Any(step => step.Action == "PrepareWindow" &&
            (step.WindowState is not ("Normal" or "Maximized") || step.TimeoutMilliseconds is < 500 or > 120000 ||
             !string.IsNullOrWhiteSpace(step.ReadyControl) && !WorkflowControlIdentifierPolicy.TryParse(step.ReadyControl, out _))))
            return "Configure a preparação da janela: estado normal ou maximizado, tempo limite e controle de prontidão válido (opcional).";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action is "ClickImage" or "WaitImage" && (string.IsNullOrWhiteSpace(step.Value) || !WorkflowTimeoutPolicy.IsValid(step.TimeoutMilliseconds))))
            return "Escolha uma imagem de referência e um tempo limite entre 100 e 120000 ms.";
        if (steps.Where(step => !step.Disabled).Any(step => step.RetryCount is < 0 or > 10)) return "Use de 0 a 10 novas tentativas por etapa.";
        if (steps.Where(step => !step.Disabled).Any(step => step.Action is "Focus" or "ClickControl" or "SetControlValue" && step.WaitForTarget && !WorkflowTimeoutPolicy.IsValid(step.TimeoutMilliseconds)))
            return "O tempo limite de espera do alvo deve ficar entre 100 e 120000 ms.";
        var dynamicNames = phrases
            .SelectMany(phrase => Regex.Matches(phrase, "\\{\\{([A-Za-z][A-Za-z0-9_]{0,39})\\}\\}").Select(match => match.Groups[1].Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var availableAtRuntime = new HashSet<string>(dynamicNames, StringComparer.OrdinalIgnoreCase);
        availableAtRuntime.UnionWith(_settings.WorkflowVariables.Select(variable => variable.Name));
        availableAtRuntime.UnionWith(testInputs ?? Enumerable.Empty<string>());
        availableAtRuntime.UnionWith(WorkflowEditingPolicy.Inputs(steps));
        foreach (var step in steps.Where(step => !step.Disabled))
        {
            if ((step.Action is "ReadScreenText" or "ForEach" or "PromptVariable" or "SetVariable" or "ListenVoice" or "ReadControl" ||
                 step.Action == "JmdCommand" && WorkflowJmdCommandPolicy.CapturesResult(step.Value)) &&
                !Regex.IsMatch(step.VariableName, "^[A-Za-z][A-Za-z0-9_]{0,39}$"))
                return "Informe um nome de variável começando por letra e usando apenas letras, números ou sublinhado (até 40 caracteres).";
            if (step.Action == "PromptVariable" && string.IsNullOrWhiteSpace(step.Value)) return "Informe a pergunta para solicitar o valor.";
            if (step.Action == "SetVariable" && string.IsNullOrWhiteSpace(step.Value)) return "Informe o texto ou valor para guardar na variável.";
            if (step.Action == "IfVariable" && string.IsNullOrWhiteSpace(step.Value)) return "Informe o nome da variável que será verificada.";
            if (step.Action == "IfVariable" && !availableAtRuntime.Contains(step.Value))
                return $"A variável {step.Value} precisa ser definida em uma etapa anterior ou nas variáveis globais.";
            if (step.Action == "CallWorkflow")
            {
                WorkflowCallMappingPolicy.TryParse(step.InputMappings, out var inputs);
                WorkflowCallMappingPolicy.TryParse(step.OutputMappings, out var outputs);
                foreach (var mapping in inputs)
                {
                    foreach (var token in Regex.Matches(mapping.Source, "\\{\\{([A-Za-z][A-Za-z0-9_]{0,39})\\}\\}").Select(match => match.Groups[1].Value))
                        if (!WorkflowSpeechTemplatePolicy.IsBuiltInVariable(token) && !availableAtRuntime.Contains(token))
                            return $"A variável {{{{{token}}}}} precisa ser definida antes da chamada do workflow.";
                }
                foreach (var mapping in outputs) availableAtRuntime.Add(mapping.Target);
            }
            if (step.Action == "CopyText" && string.IsNullOrEmpty(step.Value)) return "Informe o texto que será copiado.";
            if (step.Action == "CopyHyperlink" && (string.IsNullOrWhiteSpace(step.Value) || string.IsNullOrWhiteSpace(step.DisplayText)))
                return "Informe o endereço do hiperlink e o texto visível.";
            var templates = step.Action == "PrepareWindow" ? new[] { step.Value, step.ReadyControl }
                : step.Action is "CopyHyperlink" or "SetControlValue" ? new[] { step.Value, step.DisplayText }
                : step.Action is "IfControl" or "IfVariable" ? new[] { step.ExpectedControlValue }
                : new[] { step.Value };
            if (step.RecordedLiteral && step.Action == "Type") templates = [];
            else if (step.RecordedLiteral && step.Action == "SetControlValue") templates = [step.Value];
            foreach (var token in templates.SelectMany(template => Regex.Matches(template, "\\{\\{([A-Za-z][A-Za-z0-9_]{0,39})\\}\\}").Select(match => match.Groups[1].Value)))
            {
                if (!WorkflowSpeechTemplatePolicy.IsBuiltInVariable(token) && !availableAtRuntime.Contains(token))
                    return $"A variável {{{{{token}}}}} precisa ser capturada por uma frase de voz, cadastrada globalmente ou definida em uma etapa anterior.";
            }
            if (step.Action is "ReadScreenText" or "ForEach" or "PromptVariable" or "SetVariable" or "ListenVoice" or "ReadControl" ||
                step.Action == "JmdCommand" && WorkflowJmdCommandPolicy.CapturesResult(step.Value))
                availableAtRuntime.Add(step.VariableName);
        }
        if (shortcutText.Length > 0 && !ShortcutParser.TryParse(shortcutText, out _, out var shortcutError)) return shortcutError ?? "Atalho inválido.";
        if (shortcutText.Length > 0 && HasShortcutConflict(shortcutText, exceptId)) return "Essa combinação de teclas já está associada a outro comando.";
        if (VoicePhrasePolicy.HasDuplicate(phrases) || VoicePhrasePolicy.ConflictsWith(phrases,
                _settings.VoicePhrases.Where(pair => pair.Key != exceptId).SelectMany(pair => pair.Value)))
            return "Uma dessas frases do Jey já está associada a outro comando. Escolha frases exclusivas.";
        return null;
    }

    private bool IsWorkflowInvokableJmdCommand(string commandId)
        => commandId is not ("applicationToolbox" or "createCustomShortcut" or "workflowStudio" or "disableJmdForApp" or "enableJmdForApp" or "hibernate" or "suspend" or "lock") &&
           _commands.Any(command => command.Id == commandId && !command.IsCustomShortcut);

    private void EditCustomCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var entry = _settings.CustomShortcuts.FirstOrDefault(item => item.Id == id);
        if (entry is not null) CreateCustomShortcutFromDialog(entry);
    }

    private void EditShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var command = _commands.FirstOrDefault(item => item.Id == id);
        if (command is null || command.IsCustomShortcut) return;
        if (ReferenceEquals(_editingInlineCommand, command))
        {
            CancelInlineShortcutEdit();
            return;
        }
        CancelInlineShortcutEdit();
        _editingInlineCommand = command;
        _inlinePreviousHotkeysPausedForSearch = _hotkeysPausedForSearch;
        _hotkeysPausedForSettings = true;
        _hotkeysPausedForSearch = false;
        _hotkeys?.UnregisterAll();
        var shortcut = GetShortcut(id);
        command.DraftShortcut = shortcut == "Sem atalho" ? string.Empty : shortcut;
        command.DraftVoicePhrases = GetVoicePhrasesText(id);
        command.IsEditing = true;
        Dispatcher.BeginInvoke(() =>
        {
            CommandsList.ScrollIntoView(command);
            if (CommandsList.ItemContainerGenerator.ContainerFromItem(command) is { } container &&
                FindVisualChildByTag<TextBox>(container, id) is { } editor)
            {
                editor.Focus();
                editor.SelectAll();
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static T? FindVisualChildByTag<T>(DependencyObject parent, string tag) where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match && match.Tag as string == tag) return match;
            var nested = FindVisualChildByTag<T>(child, tag);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void InlineShortcutEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox editor || editor.Tag is not string id || _editingInlineCommand?.Id != id) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((key is Key.Back or Key.Delete) && Keyboard.Modifiers == ModifierKeys.None)
        {
            _editingInlineCommand.DraftShortcut = string.Empty;
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (IsKeyDown(VkLWin) || IsKeyDown(VkRWin)) modifiers |= ShortcutModifiers.Windows;
        if (modifiers == ShortcutModifiers.None)
        {
            SetStatus("Inclua Ctrl, Alt, Shift ou Win na combinação.", false);
            return;
        }
        _editingInlineCommand.DraftShortcut = new ShortcutBinding(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
    }

    private void SaveInlineShortcutEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id } || _editingInlineCommand is not { } command || command.Id != id) return;
        var shortcut = command.DraftShortcut.Trim();
        if (shortcut.Length > 0 && !ShortcutParser.TryParse(shortcut, out _, out var shortcutError))
        {
            SetStatus(shortcutError ?? "Atalho inválido.", false);
            return;
        }
        if (shortcut.Length > 0 && HasShortcutConflict(shortcut, id))
        {
            SetStatus("Essa combinação de teclas já está associada a outro comando.", false);
            return;
        }

        var phrases = ParseVoicePhrases(command.DraftVoicePhrases);
        var existingPhrases = _settings.VoicePhrases.Where(pair => pair.Key != id).SelectMany(pair => pair.Value);
        if (VoicePhrasePolicy.HasDuplicate(phrases) || VoicePhrasePolicy.ConflictsWith(phrases, existingPhrases))
        {
            SetStatus("Uma dessas frases do Jey já está associada a outro comando. Escolha frases exclusivas.", false);
            return;
        }

        var hadShortcut = _settings.Shortcuts.TryGetValue(id, out var previousShortcut);
        var hadPhrases = _settings.VoicePhrases.TryGetValue(id, out var previousPhrases);
        _settings.Shortcuts[id] = shortcut;
        if (phrases.Count == 0) _settings.VoicePhrases.Remove(id);
        else _settings.VoicePhrases[id] = phrases;
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (hadShortcut) _settings.Shortcuts[id] = previousShortcut!;
            else _settings.Shortcuts.Remove(id);
            if (hadPhrases) _settings.VoicePhrases[id] = previousPhrases!;
            else _settings.VoicePhrases.Remove(id);
            SetStatus($"Não foi possível salvar o atalho: {exception.Message}", false);
            return;
        }

        command.Shortcut = IsJeyAction(id) && string.IsNullOrWhiteSpace(shortcut) ? "Sem atalho" : shortcut;
        command.VoicePhrasesDisplay = GetVoicePhrasesDisplay(id);
        UpdateVoiceCommandPhrases();
        SetStatus("Atalho e comandos Jey atualizados.", true);
        FinishInlineShortcutEdit();
    }

    private void CancelInlineShortcutEdit_Click(object sender, RoutedEventArgs e) => CancelInlineShortcutEdit();

    private void CancelInlineShortcutEdit()
    {
        if (_editingInlineCommand is null) return;
        _editingInlineCommand.IsEditing = false;
        _editingInlineCommand = null;
        FinishInlineShortcutEdit();
    }

    private void FinishInlineShortcutEdit()
    {
        if (_editingInlineCommand is not null) _editingInlineCommand.IsEditing = false;
        _editingInlineCommand = null;
        _hotkeysPausedForSettings = false;
        _hotkeysPausedForSearch = _inlinePreviousHotkeysPausedForSearch;
        RegisterConfiguredShortcuts(resetRegistrations: true);
        RefreshCommandStatuses();
        RefreshShortcutStatuses();
    }

    private void RemoveCustomCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        var entry = _settings.CustomShortcuts.FirstOrDefault(item => item.Id == id);
        if (entry is null) return;
        RemoveCustomShortcut_Click(new Button { Tag = entry }, e);
    }

    private void ManageWorkflowVariables()
    {
        var dialog = new WorkflowVariablesWindow(_settings.WorkflowVariables, PrepareWindowForCaptureExclusion);
        PrepareWindowForCaptureExclusion(dialog);
        _showingDialog = true;
        bool accepted;
        try { accepted = dialog.ShowDialog() == true; }
        finally { _showingDialog = false; }
        if (!accepted) return;

        var previous = _settings.WorkflowVariables;
        _settings.WorkflowVariables = dialog.Variables;
        try
        {
            _settingsStore.Save(_settings);
            BuildWorkflowSettingsPanel();
            SetStatus("Variáveis dos workflows salvas.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.WorkflowVariables = previous;
            SetStatus($"Não foi possível salvar as variáveis: {exception.Message}", false);
        }
    }

    private void RemoveCustomShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CustomShortcutEntry entry }) return;
        var savedPhrases = _settings.VoicePhrases.TryGetValue(entry.Id, out var phrases) ? phrases : null;
        _hotkeys?.Unregister(entry.Id);
        _settings.CustomShortcuts.Remove(entry);
        _settings.VoicePhrases.Remove(entry.Id);
        var commandRow = _commands.FirstOrDefault(command => command.Id == entry.Id);
        if (commandRow is not null) _commands.Remove(commandRow);
        try
        {
            _settingsStore.Save(_settings);
            BuildWorkflowSettingsPanel();
            SetStatus($"Atalho personalizado removido: {entry.Name}.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.CustomShortcuts.Add(entry);
            if (savedPhrases is not null) _settings.VoicePhrases[entry.Id] = savedPhrases;
            BuildWorkflowSettingsPanel();
            _commands.Add(new CommandRow(entry.Id, entry.Name, DescribeCustomWorkflow(entry), entry.Shortcut)
            {
                IsCustomShortcut = true,
                VoicePhrasesDisplay = GetVoicePhrasesDisplay(entry.Id)
            });
            SetStatus($"Não foi possível remover o atalho: {exception.Message}", false);
        }
        UpdateVoiceCommandPhrases();
    }

    private void BuildSnippetManagementPage()
    {
        SnippetPageTitle.Text = $"Textos salvos ({_settings.Snippets.Count})";
        SnippetManagementPanel.Children.Clear();
        RenderSnippetSettings(SnippetManagementPanel);
    }

    private void AddSnippetButton_Click(object sender, RoutedEventArgs e)
        => EditSnippet(null, null);

    private void RenderSnippetSettings(System.Windows.Controls.Panel targetPanel)
    {
        if (_settings.Snippets.Count == 0)
        {
            targetPanel.Children.Add(new TextBlock
            {
                Text = "Nenhum texto salvo ainda. Você também pode selecionar um texto e usar o atalho de cadastro rápido.",
                Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(2, 8, 2, 4)
            });
            return;
        }

        foreach (var snippet in _settings.Snippets.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(actions, Dock.Right);
            var edit = new Button { Content = "Editar", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(6, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            edit.Click += (_, _) => EditSnippet(snippet, null);
            var delete = new Button { Content = "Excluir", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(6, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            delete.Click += (_, _) => DeleteSnippet(snippet);
            actions.Children.Add(edit);
            actions.Children.Add(delete);
            row.Children.Add(actions);
            var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            description.Children.Add(new TextBlock { Text = snippet.Title, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            description.Children.Add(new TextBlock
            {
                Text = snippet.Text,
                Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
                FontSize = 11,
                Margin = new Thickness(0, 3, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            row.Children.Add(description);
            targetPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(49, 52, 61)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Child = row
            });
        }
    }

    private SnippetEntry? EditSnippet(SnippetEntry? existing, RichClipboardContent? captured, Window? owner = null)
    {
        var dialog = new SnippetEditorWindow(existing, captured);
        PrepareWindowForCaptureExclusion(dialog);
        if (owner is not null) dialog.Owner = owner;
        else if (IsVisible) dialog.Owner = this;
        _showingDialog = true;
        bool accepted;
        try { accepted = dialog.ShowDialog() == true; }
        finally { _showingDialog = false; }
        if (accepted && dialog.WasDeleted && existing is not null)
        {
            DeleteSnippet(existing, confirm: false);
            return null;
        }
        if (!accepted || dialog.Result is not { } edited) return null;
        var index = _settings.Snippets.FindIndex(item => item.Id == edited.Id);
        var original = index >= 0 ? _settings.Snippets[index] : null;
        if (index < 0) _settings.Snippets.Add(edited);
        else _settings.Snippets[index] = edited;
        if (!SaveSnippetsAndRefresh())
        {
            if (index < 0) _settings.Snippets.RemoveAll(item => item.Id == edited.Id);
            else _settings.Snippets[index] = original!;
            return null;
        }
        return edited;
    }

    private void DeleteSnippet(SnippetEntry snippet, bool confirm = true)
    {
        if (confirm)
        {
            _showingDialog = true;
            MessageBoxResult result;
            try { result = MessageBox.Show(this, $"Excluir o texto ‘{snippet.Title}’?", "Excluir texto salvo", MessageBoxButton.YesNo, MessageBoxImage.Question); }
            finally { _showingDialog = false; }
            if (result != MessageBoxResult.Yes) return;
        }
        var index = _settings.Snippets.FindIndex(item => item.Id == snippet.Id);
        _settings.Snippets.RemoveAt(index);
        if (!SaveSnippetsAndRefresh()) _settings.Snippets.Insert(index, snippet);
    }

    private bool SaveSnippetsAndRefresh()
    {
        try
        {
            _settingsStore.Save(_settings);
            BuildSnippetManagementPage();
            SetStatus("Textos salvos atualizados.", true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar os textos: {exception.Message}", false);
            return false;
        }
    }

    private async Task CaptureSnippetAsync(VoiceCommandInvocation? voiceCommand = null)
    {
        var sourceWindow = _previousWindow;
        if (sourceWindow == IntPtr.Zero || !await _keyboard.WaitForModifiersReleasedAsync())
        {
            Notify("JMD", "Solte Ctrl, Alt, Shift e Win para copiar a seleção.", false);
            return;
        }
        if (_keyboard.GetForegroundWindow() != sourceWindow)
        {
            Notify("JMD", "A janela ativa mudou antes de copiar. Tente novamente.", false);
            return;
        }
        var before = _clipboard.SequenceNumber;
        if (!_keyboard.SendCopy())
        {
            Notify("JMD", "O Windows não permitiu copiar a seleção.", false);
            return;
        }
        for (var attempt = 0; attempt < 24 && _clipboard.SequenceNumber == before; attempt++)
            await Task.Delay(25);
        if (_clipboard.SequenceNumber == before)
        {
            Notify("JMD", "Nenhum texto selecionado foi copiado.", false);
            return;
        }
        var content = _clipboard.TryGetRichContent();
        if (content is null || (string.IsNullOrWhiteSpace(content.Text) && string.IsNullOrWhiteSpace(content.Rtf) && string.IsNullOrWhiteSpace(content.Html)))
        {
            Notify("JMD", "A seleção copiada não contém texto compatível.", false);
            return;
        }

        var dialog = new SnippetTitleWindow();
        PrepareWindowForCaptureExclusion(dialog);
        if (dialog.ShowDialog() != true || dialog.SnippetTitle is not { } title) return;
        var snippet = new SnippetEntry
        {
            Title = title,
            Text = content.Text,
            Rtf = content.Rtf,
            Html = content.Html
        };
        _settings.Snippets.Add(snippet);
        try
        {
            _settingsStore.Save(_settings);
            var historyId = RecordActionHistory($"Salvar texto: {snippet.Title}", string.Empty, snippet.Text, voiceCommand);
            Notify("JMD", $"Texto salvo: {snippet.Title}", true, historyId);
            if (_navigation.CurrentPage == AppPage.ShortcutSettings) BuildSnippetManagementPage();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.Snippets.RemoveAll(item => item.Id == snippet.Id);
            Notify("JMD", $"Não foi possível salvar o texto: {exception.Message}", false);
        }
    }

    private async Task InsertSavedSnippetAsync(VoiceCommandInvocation? voiceCommand = null)
    {
        if (_settings.Snippets.Count == 0)
        {
            Notify("JMD", "Ainda não há textos salvos. Cadastre um nas configurações ou use o atalho de captura.", false);
            return;
        }
        var sourceWindow = _previousWindow;
        var picker = new SnippetPickerWindow(_settings.Snippets, (snippet, owner) => EditSnippet(snippet, null, owner),
            snippet => _settings.Snippets.All(item => item.Id != snippet.Id));
        PrepareWindowForCaptureExclusion(picker);
        if (IsVisible) picker.Owner = this;
        var wasShowingDialog = _showingDialog;
        _showingDialog = true;
        bool selected;
        try { selected = picker.ShowDialog() == true; }
        finally { _showingDialog = wasShowingDialog; }
        if (!selected || picker.SelectedSnippet is not { } snippet) return;
        if (!await _keyboard.WaitForModifiersReleasedAsync())
        {
            Notify("JMD", "Solte as teclas modificadoras e tente novamente.", false);
            return;
        }
        var content = new RichClipboardContent(snippet.Text, snippet.Rtf, snippet.Html);
        if (!_clipboard.TrySetRichContent(content))
        {
            Notify("JMD", "Não foi possível preparar o texto no clipboard.", false);
            return;
        }
        await Task.Delay(80);
        if (sourceWindow == IntPtr.Zero || !SetForegroundWindow(sourceWindow))
        {
            Notify("JMD", "Não foi possível voltar ao aplicativo anterior; o texto está no clipboard.", false);
            return;
        }
        await Task.Delay(80);
        if (_keyboard.GetForegroundWindow() != sourceWindow || !_keyboard.SendPaste())
        {
            Notify("JMD", "Não foi possível colar. O texto está disponível no clipboard.", false);
            return;
        }
        var historyId = RecordActionHistory($"Inserir texto salvo: {snippet.Title}", snippet.Title, snippet.Text, voiceCommand);
        Notify("JMD", $"Texto inserido: {snippet.Title}", true, historyId);
    }

    private void CopyExplorerSelectedPaths()
    {
        var paths = GetExplorerSelectedPaths(_previousWindow);
        if (paths.Count == 0)
        {
            Notify("JMD", "Selecione um ou mais arquivos ou pastas no Windows Explorer.", false);
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, paths));
            Notify("JMD", paths.Count == 1 ? "Caminho copiado para a área de transferência." : $"{paths.Count} caminhos copiados para a área de transferência.", true);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException)
        {
            Notify("JMD", $"Não foi possível copiar os caminhos: {exception.Message}", false);
        }
    }

    private async Task SearchFilesAsync()
    {
        var clipboardPaths = ReadClipboardSearchPaths();
        var explorer = ExplorerSearchContext.Capture(_previousWindow);
        var selectedText = await CaptureSelectedTextForFileSearchAsync();
        var context = FileSearchContextPolicy.Resolve(selectedText, explorer.SelectedPaths, explorer.DirectoryPath, clipboardPaths);
        var dialog = new FileTextSearchWindow(context.Paths, context.Query, _settings.SearchFilesIgnoreCase, _settings.SearchFilesShowLine, _settings.SearchFilesIncludeSubdirectories);
        PrepareWindowForCaptureExclusion(dialog);
        if (IsVisible) dialog.Owner = this;
        var wasShowingDialog = _showingDialog;
        _showingDialog = true;
        try { dialog.ShowDialog(); }
        finally
        {
            _showingDialog = wasShowingDialog;
            _settings.SearchFilesIgnoreCase = dialog.IgnoreCase;
            _settings.SearchFilesShowLine = dialog.ShowLine;
            _settings.SearchFilesIncludeSubdirectories = dialog.IncludeSubdirectories;
            try { _settingsStore.Save(_settings); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                SetStatus($"Não foi possível salvar as opções da busca: {exception.Message}", false);
            }
        }
    }

    private static IReadOnlyList<string> GetExplorerSelectedPaths(IntPtr foregroundWindow) =>
        ExplorerSearchContext.Capture(foregroundWindow).SelectedPaths;

    private async Task<string?> CaptureSelectedTextForFileSearchAsync()
    {
        var sourceWindow = _previousWindow;
        if (sourceWindow == IntPtr.Zero || _keyboard.GetForegroundWindow() != sourceWindow ||
            !await _keyboard.WaitForModifiersReleasedAsync() || _keyboard.GetForegroundWindow() != sourceWindow)
            return null;

        System.Windows.IDataObject? previousClipboard = null;
        var previousRichContent = _clipboard.TryGetRichContent();
        try { previousClipboard = System.Windows.Clipboard.GetDataObject(); }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException) { }

        var sequenceBeforeCopy = _clipboard.SequenceNumber;
        if (!_keyboard.SendCopy()) return null;

        string? selectedText = null;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(25);
            if (_clipboard.SequenceNumber == sequenceBeforeCopy) continue;
            try
            {
                if (System.Windows.Clipboard.ContainsFileDropList())
                    selectedText = string.Join(Environment.NewLine, System.Windows.Clipboard.GetFileDropList().Cast<string>());
                else selectedText = await _clipboard.TryGetTextAsync();
            }
            catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException) { }

            break;
        }

        if (_clipboard.SequenceNumber != sequenceBeforeCopy)
        {
            try
            {
                if (previousClipboard is not null) System.Windows.Clipboard.SetDataObject(previousClipboard, true);
                else if (previousRichContent is not null) _clipboard.TrySetRichContent(previousRichContent);
            }
            catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException)
            {
                if (previousRichContent is not null) _clipboard.TrySetRichContent(previousRichContent);
            }
        }
        return selectedText;
    }

    private static IReadOnlyList<string> ReadClipboardSearchPaths()
    {
        try
        {
            var paths = new List<string>();
            if (System.Windows.Clipboard.ContainsFileDropList())
                paths.AddRange(System.Windows.Clipboard.GetFileDropList().Cast<string>());
            if (paths.Count == 0 && System.Windows.Clipboard.ContainsText())
            {
                paths.AddRange(FileSearchContextPolicy.ParsePaths(System.Windows.Clipboard.GetText()));
            }
            return paths.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException)
        {
            return [];
        }
    }

    private long? RecordActionHistory(string commandName, string beforeValue, string afterValue,
        VoiceCommandInvocation? voiceCommand = null, bool isFailure = false, string? failureDetails = null, string? taskId = null,
        string? details = null)
    {
        if (_historyStore is null) return null;
        try
        {
            return RecordCommandHistory(commandName, beforeValue, afterValue, voiceCommand, isFailure, failureDetails, taskId, details);
        }
        catch (Exception exception)
        {
            SetStatus($"Não foi possível salvar a ação no histórico: {exception.Message}", false);
            return null;
        }
    }

    private static readonly string[] ShortcutIds =
    [
        "palette", "clipboard", "selection", "upperCase", "lowerCase", "titleCase", "jsonPretty", "jsonCompact",
        "snippets", "saveSnippet", "draftSave", "draftRestore", "repeatNotification", "searchFiles", "copyExplorerPaths", "applicationUsageReport", "todoCreate", "todoAppendSelection", "todoPanel", "todoPanelClose", "screenShare", "desktopScreenShare", "about",
        "checkUpdates", "transcribe", "createCustomShortcut", "workflowStudio", "applicationToolbox", "disableJmdForApp", "enableJmdForApp",
        .. SystemPowerCommandCatalog.All.Select(command => command.Id)
    ];

    private static bool IsJeyAction(string id) => id is "about" or "checkUpdates" or "transcribe" || SystemPowerCommandCatalog.TryGet(id, out _);

    private string GetShortcut(string id)
    {
        if (_settings.Shortcuts.TryGetValue(id, out var value)) return value;
        var customShortcut = _settings.CustomShortcuts.FirstOrDefault(shortcut => shortcut.Id == id);
        if (customShortcut is not null)
            return string.IsNullOrWhiteSpace(customShortcut.Shortcut) ? "Sem atalho" : customShortcut.Shortcut;
        try { return ShortcutDefaults.ForCommand(id); }
        catch (ArgumentOutOfRangeException) { return string.Empty; }
    }

    private void SetShortcutStatus(string id, string status, bool active)
    {
        var row = _shortcutRows.FirstOrDefault(item => item.Id == id);
        if (row is not null)
        {
            row.Status = status;
            row.StatusBrush = active ? new SolidColorBrush(Color.FromRgb(180, 243, 106)) : new SolidColorBrush(Color.FromRgb(255, 145, 135));
            RefreshShortcutStatuses();
        }
    }

    private void RefreshShortcutStatuses()
    {
        foreach (var row in _shortcutRows)
        {
            if (_shortcutStatusLabels.TryGetValue(row.Id, out var textBlock))
            {
                textBlock.Text = row.Status;
                textBlock.Foreground = row.StatusBrush;
            }
        }
    }

    private void RefreshCommandStatuses()
    {
        foreach (var command in _commands)
        {
            var isVoiceAction = IsJeyAction(command.Id);
            var shortcut = GetShortcut(command.Id);
            command.Shortcut = isVoiceAction && string.IsNullOrWhiteSpace(shortcut) ? "Sem atalho" : shortcut;
            command.VoicePhrasesDisplay = GetVoicePhrasesDisplay(command.Id);
            var shortcutRow = _shortcutRows.FirstOrDefault(row => row.Id == command.Id);
            command.Status = shortcutRow?.Status ?? (isVoiceAction ? "Comando por voz" : "Atalho configurável");
            command.StatusBrush = shortcutRow?.StatusBrush ?? new SolidColorBrush(Color.FromRgb(150, 155, 167));
        }
    }

    private void ShortcutEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox editor || editor.Tag is not ShortcutRow row) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (IsKeyDown(VkLWin) || IsKeyDown(VkRWin)) modifiers |= ShortcutModifiers.Windows;
        if (modifiers == ShortcutModifiers.None)
        {
            row.Status = "Inclua Ctrl, Alt, Shift ou Win na combinação.";
            RefreshShortcutStatuses();
            return;
        }

        var binding = new ShortcutBinding(modifiers, KeyInterop.VirtualKeyFromKey(key));
        var duplicate = _shortcutRows.FirstOrDefault(other => other.Id != row.Id && other.Enabled &&
            ShortcutParser.TryParse(GetShortcut(other.Id), out var otherBinding, out _) && otherBinding == binding);
        if (duplicate is not null)
        {
            row.Status = $"Já atribuída a {duplicate.Name}.";
            row.StatusBrush = new SolidColorBrush(Color.FromRgb(255, 145, 135));
            RefreshShortcutStatuses();
            return;
        }

        if (HasShortcutConflict(new ShortcutBinding(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString(), row.Id))
        {
            row.Status = "Já atribuída a outro comando, inclusive personalizado.";
            row.StatusBrush = new SolidColorBrush(Color.FromRgb(255, 145, 135));
            RefreshShortcutStatuses();
            return;
        }

        string? error = null;
        if (row.Enabled && !_navigation.IsEditingShortcuts && (_hotkeys is null || !_hotkeys.TryRegister(row.Id, binding, out error)))
        {
            row.Status = error ?? "Atalho indisponível.";
            row.StatusBrush = new SolidColorBrush(Color.FromRgb(255, 145, 135));
            RefreshShortcutStatuses();
            return;
        }

        var shortcut = binding.ToString();
        _settings.Shortcuts[row.Id] = shortcut;
        var saved = true;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            saved = false;
            SetStatus($"Atalho ativo, mas não foi possível salvar: {exception.Message}", false);
        }
        row.Shortcut = shortcut;
        FilterShortcutSettings();
        row.Status = row.Enabled
            ? _navigation.IsEditingShortcuts ? "Ativado ao sair das configurações" : "Ativo"
            : "Desativado";
        row.StatusBrush = row.Enabled
            ? new SolidColorBrush(Color.FromRgb(180, 243, 106))
            : new SolidColorBrush(Color.FromRgb(150, 155, 167));
        editor.Text = shortcut;
        RefreshCommandStatuses();
        RefreshShortcutStatuses();
        if (saved) SetStatus($"Atalho atualizado: {shortcut}", true);
    }

    private async Task<bool> HandleHotkeyAsync(string id, VoiceCommandInvocation? voiceCommand = null,
        IReadOnlyDictionary<string, string>? dynamicVariables = null, string? matchedPhrase = null, IntPtr targetWindow = default, bool workflowCommand = false)
    {
        if ((_workflowRecording || _toolboxConfigurationOpen) && !workflowCommand) return false;
        try
        {
            if (voiceCommand is null)
                ActivationSoundService.PlayShortcutActivated(_settings.ShortcutActivatedSound);
            else
                ActivationSoundService.PlayVoiceCommandFound(_settings.VoiceCommandFoundSound);
            _previousWindow = targetWindow != IntPtr.Zero ? targetWindow : _keyboard.GetForegroundWindow();
            var succeeded = true;
            switch (id)
            {
                case "repeatNotification":
                    succeeded = RepeatRecentNotification();
                    break;
                case "searchFiles":
                    await SearchFilesAsync();
                    break;
                case "copyExplorerPaths":
                    CopyExplorerSelectedPaths();
                    break;
                case "applicationUsageReport":
                    ShowApplicationUsageReport();
                    break;
                case "disableJmdForApp":
                    DisableJmdForForegroundApp();
                    break;
                case "enableJmdForApp":
                    EnableJmdForForegroundApp();
                    break;
                case "todoCreate":
                    await CreateTodoTaskAsync();
                    break;
                case "todoAppendSelection":
                    await AppendSelectionToTodoTaskAsync();
                    break;
                case "todoPanel":
                    ShowTodoTaskPanel();
                    break;
                case "todoPanelClose":
                    _todoTaskPanel?.Hide();
                    break;
                case "screenShare":
                    await StartAndroidScreenShareFromDesktopAsync();
                    break;
                case "desktopScreenShare":
                    await ToggleDesktopScreenShareFromDesktopAsync();
                    break;
                case "palette":
                    ShowPalette();
                    if (voiceCommand is not null)
                        RecordActionHistory("Abrir paleta", string.Empty, string.Empty, voiceCommand);
                    break;
                case "about":
                    if (VoiceCommandNavigationPolicy.OpensAboutPage(id)) ShowAboutPage();
                    if (voiceCommand is not null)
                        RecordActionHistory("Abrir Sobre", string.Empty, string.Empty, voiceCommand);
                    break;
                case "checkUpdates":
                    if (VoiceCommandNavigationPolicy.OpensAboutPage(id)) ShowAboutPage();
                    if (voiceCommand is not null)
                        RecordActionHistory("Verificar atualizações JMD", string.Empty, string.Empty, voiceCommand);
                    CheckUpdatesButton_Click(this, new RoutedEventArgs());
                    break;
                case "transcribe":
                    await StartDictationAsync(voiceCommand?.Transcript);
                    break;
                case "hibernate":
                case "suspend":
                case "lock":
                    succeeded = ExecuteSystemPowerCommand(id);
                    if (succeeded && voiceCommand is not null && SystemPowerCommandCatalog.TryGet(id, out var powerCommand))
                        RecordActionHistory(powerCommand.Name, string.Empty, powerCommand.Description, voiceCommand);
                    break;
                case "applicationToolbox":
                    _applicationToolbox?.Toggle();
                    break;
                case "workflowStudio":
                    CreateCustomShortcutFromDialog(startRecording: true);
                    break;
                case "createCustomShortcut":
                    CreateCustomShortcutFromDialog();
                    break;
                case "clipboard":
                    await TransformClipboardAsync(voiceCommand);
                    break;
                case "selection":
                    await TransformSelectionAsync(voiceCommand);
                    break;
                case "upperCase":
                case "lowerCase":
                case "titleCase":
                    await TransformTextCaseAsync(id, voiceCommand);
                    break;
                case "jsonPretty":
                    await TransformStructuredDataAsync(StructuredDataLayout.Pretty, voiceCommand);
                    break;
                case "jsonCompact":
                    await TransformStructuredDataAsync(StructuredDataLayout.Compact, voiceCommand);
                    break;
                case "snippets":
                    await InsertSavedSnippetAsync(voiceCommand);
                    break;
                case "saveSnippet":
                    await CaptureSnippetAsync(voiceCommand);
                    break;
                case "draftSave":
                    await SaveDraftAsync(voiceCommand);
                    break;
                case "draftRestore":
                    await RestoreDraftAsync(voiceCommand);
                    break;
                default:
                    var customShortcut = _settings.CustomShortcuts.FirstOrDefault(shortcut => shortcut.Id == id);
                    if (customShortcut is not null) succeeded = await RunCustomWorkflowAsync(customShortcut, voiceCommand, dynamicVariables, matchedPhrase);
                    break;
            }
            return succeeded;
        }
        catch (Exception exception)
        {
            if (_commandExecutionContext.Value is { } executionContext)
            {
                executionContext.Failed = true;
                executionContext.FailureMessage = exception.ToString();
            }
            CriticalErrorLog.Write($"Executar comando {id}", exception);
            SetStatus($"Operação falhou: {exception.Message}", false, exception.ToString());
            return false;
        }
    }

    private async Task SaveDraftAsync(VoiceCommandInvocation? voiceCommand = null)
    {
        if (!await _keyboard.WaitForModifiersReleasedAsync()) return;
        if (!_focusedText.HasEditableTextFocus())
        {
            Notify("JMD", "O foco atual não está em um campo de texto editável.", false);
            return;
        }
        var draft = _focusedText.ReadSelection();
        if (string.IsNullOrWhiteSpace(draft))
        {
            draft = await CaptureFocusedSelectionAsync();
        }
        if (string.IsNullOrWhiteSpace(draft))
        {
            _keyboard.SendHome();
            _keyboard.SendShiftEnd();
            await Task.Delay(40);
            draft = _focusedText.ReadSelection();
            if (string.IsNullOrWhiteSpace(draft)) draft = await CaptureFocusedSelectionAsync();
        }
        if (string.IsNullOrWhiteSpace(draft))
        {
            Notify("JMD", "Nenhum texto selecionado no campo ativo.", false);
            return;
        }
        if (!_focusedText.DeleteSelection())
        {
            Notify("JMD", "Não foi possível apagar o texto selecionado.", false);
            return;
        }
        _draftStack.Push(draft);
        var historyId = RecordActionHistory(DraftStack.SavedCommandName, string.Empty, draft, voiceCommand);
        Notify("JMD", $"Rascunho salvo ({_draftStack.Count} na pilha).", true, historyId);
    }

    private async Task<bool> RunCustomWorkflowAsync(CustomShortcutEntry shortcut, VoiceCommandInvocation? voiceCommand = null,
        IReadOnlyDictionary<string, string>? dynamicVariables = null, string? matchedPhrase = null, bool isTestExecution = false,
        Dictionary<string, string>? sharedWorkflowVariables = null, HashSet<string>? workflowCallStack = null,
        WorkflowExecutionSession? execution = null)
    {
        var ownsExecution = execution is null;
        execution ??= new WorkflowExecutionSession();
        var rootExecution = workflowCallStack is null;
        WorkflowExecutionOverlay? executionOverlay = null;
        if (ownsExecution)
        {
            executionOverlay = new WorkflowExecutionOverlay(execution);
            executionOverlay.Show();
        }
        CustomWorkflowStep? currentStep = null;
        Dictionary<string, string>? executionVariables = null;
        var stepWatch = new Stopwatch();
        var currentStepDescription = "Preparação do workflow";
        var currentStepNumber = 0;
        string? currentStepExecutionDetails = null;
        var workflowExecutionDetails = new List<string>();
        var restoreInitialFocus = _focusedText.CaptureFocusRestorer(isTestExecution ? IntPtr.Zero : _previousWindow);
        var launchedProgram = false;
        try
        {
            var scopeWindow = execution.WindowHandle != IntPtr.Zero ? execution.WindowHandle : _previousWindow;
            if (!IsWorkflowAvailableForWindow(shortcut, scopeWindow))
                throw new InvalidOperationException($"Este workflow é exclusivo de {shortcut.ApplicationName}. Ative uma janela desse aplicativo.");
            if (!await _keyboard.WaitForModifiersReleasedAsync())
                throw new InvalidOperationException("Solte as teclas modificadoras para iniciar o workflow.");
            var steps = shortcut.Steps ?? [];
            if (steps.Count == 0 && !string.IsNullOrWhiteSpace(shortcut.Target))
                steps = [new CustomWorkflowStep { Action = "Open", Value = shortcut.Target }];
            if (steps.Count == 0)
                throw new InvalidOperationException($"O workflow {shortcut.Name} não tem etapas.");
            if (!WorkflowEditingPolicy.TryLoopPairs(steps, out var loopPairs, out var loopError))
                throw new InvalidOperationException(loopError);
            var loops = new WorkflowLoopState();
            var workflowStepIds = steps.Select(step => step.Id).ToArray();
            var activeCallStack = new HashSet<string>(workflowCallStack ?? [], StringComparer.Ordinal);
            if (!WorkflowCallMappingPolicy.IsValidCallDepth(activeCallStack.Count) || !activeCallStack.Add(shortcut.Id))
                throw new InvalidOperationException("A chamada de workflows excedeu a profundidade permitida ou entrou em um ciclo.");
            var workflowVariables = sharedWorkflowVariables ??
                (voiceCommand?.Variables ?? dynamicVariables ?? new Dictionary<string, string>())
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

            executionVariables = workflowVariables;
            var neededGlobals = WorkflowEditingPolicy.Inputs(steps).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var variable in _settings.WorkflowVariables.Where(variable => neededGlobals.Contains(variable.Name)))
                if (!workflowVariables.ContainsKey(variable.Name)) workflowVariables[variable.Name] = variable.IsSecret
                    ? WorkflowVariableProtection.Unprotect(variable.ProtectedValue) : variable.Value;
            if (rootExecution)
            {
                foreach (var variable in execution.Variables) workflowVariables[variable.Key] = variable.Value;
                var runScope = steps.Skip(execution.StartIndex).Take((execution.EndIndex ?? steps.Count) - execution.StartIndex);
                foreach (var input in WorkflowEditingPolicy.Inputs(runScope))
                {
                    if (workflowVariables.ContainsKey(input)) continue;
                    var value = PromptWorkflowValue(shortcut.Name, $"Informe o valor de {input}", multiline: true);
                    if (value is null) throw new OperationCanceledException("Entrada do workflow cancelada.");
                    workflowVariables[input] = value;
                }
            }
            foreach (var secret in _settings.WorkflowVariables.Where(variable => variable.IsSecret)) execution.SecretNames.Add(secret.Name);
            var firstLaunch = true;
            var hasTypingOrKeys = steps.Where(step => !step.Disabled).Any(step => step.Action is "Key" or "Shortcut" or "Type" or "Focus" or "Click" or "ClickControl" or "SetControlValue" or "WaitControl" or "IfControl" or "PasteClipboard");
            var hasOpenStep = steps.Any(step => !step.Disabled && IsWorkflowLaunchAction(step.Action));
            if (hasTypingOrKeys && !hasOpenStep && steps[0].Action != "WaitWindow" && _previousWindow == IntPtr.Zero && execution.WindowHandle == IntPtr.Zero)
                throw new InvalidOperationException("Não foi possível identificar a janela que deve receber o texto.");
            if (hasTypingOrKeys && !hasOpenStep && steps[0].Action != "WaitWindow")
            {
                WorkflowWindowAutomation.Activate(execution.WindowHandle != IntPtr.Zero ? execution.WindowHandle : _previousWindow);
                await Task.Delay(100, execution.Token);
            }

            var activeWorkflowWindow = execution.WindowHandle != IntPtr.Zero ? execution.WindowHandle : _previousWindow;
            var firstStepIndex = rootExecution ? execution.StartIndex : 0;
            var endStepIndex = rootExecution ? Math.Min(execution.EndIndex ?? steps.Count, steps.Count) : steps.Count;
            for (var stepIndex = firstStepIndex; stepIndex < endStepIndex; stepIndex++)
            {
                var step = steps[stepIndex];
                currentStep = step;
                var executedIndex = stepIndex;
                await Task.Yield();
                execution.Token.ThrowIfCancellationRequested();
                if (step.Disabled) { execution.Report(step, executedIndex, "skipped", 0, "Etapa desativada.", workflowVariables); continue; }
                execution.WindowHandle = activeWorkflowWindow;
                await execution.BeforeStepAsync(step, executedIndex, workflowVariables);
                stepWatch.Restart();
                for (var attempt = 0; ; attempt++)
                {
                try
                {
                currentStepNumber = stepIndex + 1;
                currentStepExecutionDetails = null;
                currentStepDescription = step.Action switch
                {
                    "Open" => WorkflowLaunchTargetPolicy.IsUrlTarget(step.Value) ? "Abrir URL" : "Abrir programa",
                    "OpenProgram" => "Abrir programa",
                    "OpenUrl" => "Abrir URL",
                    "Speak" => "Falar texto em voz alta",
                    "PromptVariable" => "Solicitar valor",
                    "SetVariable" => "Definir variável",
                    "ListenVoice" => "Ouvir resposta por voz",
                    "IfVariable" => "Verificar variável",
                    "JmdCommand" => "Ação antiga do JMD",
                    "RunCommand" => "Executar comando do JMD",
                    "ReadControl" => "Ler texto de controle",
                    "Notify" => "Mostrar notificação",
                    "CallWorkflow" => "Chamar outro workflow",
                    "CopyText" => "Copiar texto",
                    "CopyHyperlink" => "Copiar hiperlink",
                    "PasteClipboard" => "Colar área de transferência",
                    "Shortcut" => "Atalho de teclado",
                    "ClickControl" => "Clicar em controle",
                    "SetControlValue" => "Preencher campo",
                    "Key" => "Pressionar tecla",
                    "Type" => "Digitar texto",
                    "Focus" => "Focar controle",
                    "Wait" => "Aguardar",
                    "WaitWindow" => "Aguardar janela",
                    "WaitControl" => "Aguardar controle",
                    "IfControl" => "Verificar condição do controle",
                    "Click" => "Clicar na janela",
                    "PositionWindow" => "Reposicionar janela",
                    "MaximizeWindow" => "Maximizar janela",
                    "ResizeWindow" => "Mover e redimensionar janela",
                    "PrepareWindow" => "Preparar janela gravada",
                    _ => "Executar etapa"
                };
                switch (step.Action)
                {
                    case "ClickImage":
                    case "WaitImage":
                        activeWorkflowWindow = GetWorkflowWindow(activeWorkflowWindow);
                        if (activeWorkflowWindow == IntPtr.Zero || !WorkflowWindowAutomation.Activate(activeWorkflowWindow))
                            throw new InvalidOperationException("Não encontrei a janela para reconhecimento visual.");
                        var imagePoint = await WorkflowVisualAutomation.FindImageAsync(activeWorkflowWindow,
                            ExpandWorkflowVariables(step.Value, workflowVariables), step.TimeoutMilliseconds, execution.Token);
                        if (imagePoint is null) throw new TimeoutException("A imagem não foi encontrada de forma única na janela. Confira a escala, a referência e se a janela está visível.");
                        if (step.Action == "ClickImage" && !WorkflowWindowAutomation.TryClick(activeWorkflowWindow, imagePoint.Value, WorkflowMouseAction.LeftClick))
                            throw new InvalidOperationException("Não foi possível clicar na imagem encontrada.");
                        break;
                    case "PrepareWindow":
                    {
                        using var preparationDeadline = CancellationTokenSource.CreateLinkedTokenSource(execution.Token);
                        preparationDeadline.CancelAfter(step.TimeoutMilliseconds);
                        try
                        {
                            var preparationTarget = ExpandWorkflowVariables(step.Value, workflowVariables);
                            var preparationWindow = string.IsNullOrWhiteSpace(preparationTarget)
                                ? WorkflowWindowAutomation.FindWindowByHandle(GetWorkflowWindow(activeWorkflowWindow))
                                : await WorkflowWindowAutomation.WaitForWindowAsync(preparationTarget, step.TimeoutMilliseconds, preparationDeadline.Token);
                            if (preparationWindow is null) throw new TimeoutException($"A janela ‘{preparationTarget}’ não apareceu para preparação.");
                            if (!await WorkflowWindowPreparation.WaitUntilResponsiveAsync(preparationWindow.Handle, step.TimeoutMilliseconds, preparationDeadline.Token))
                                throw new TimeoutException("O aplicativo não respondeu dentro do tempo limite de preparação.");
                            if (!WorkflowWindowPreparation.Restore(preparationWindow.Handle, step, out var usedFallbackMonitor))
                                throw new InvalidOperationException("Não foi possível restaurar a posição e o tamanho gravados da janela.");
                            activeWorkflowWindow = preparationWindow.Handle;
                            if (!WorkflowWindowAutomation.Activate(activeWorkflowWindow))
                                throw new InvalidOperationException("Não foi possível ativar a janela preparada.");
                            if (!await WorkflowWindowPreparation.WaitForStableBoundsAsync(activeWorkflowWindow, step.TimeoutMilliseconds, preparationDeadline.Token))
                                throw new TimeoutException("A posição e o tamanho da janela não estabilizaram dentro do tempo limite.");
                            if (!string.IsNullOrWhiteSpace(step.ReadyControl) && !await WaitForWorkflowControlAsync(
                                ExpandWorkflowVariables(step.ReadyControl, workflowVariables), activeWorkflowWindow, step.TimeoutMilliseconds, preparationDeadline.Token, requireEnabled: true))
                                throw new TimeoutException($"O controle ‘{step.ReadyControl}’ não ficou pronto após preparar a janela.");
                            currentStepExecutionDetails = $"Configuração restaurada: {step.WindowBounds} · {step.WindowState} · {step.MonitorDeviceName}" +
                                (usedFallbackMonitor ? "\nO monitor gravado está ausente; foi usado o monitor principal." : "") +
                                (string.IsNullOrWhiteSpace(step.ReadyControl) ? "\nA janela respondeu ao Windows." : $"\nControle pronto: {step.ReadyControl}");
                        }
                        catch (OperationCanceledException) when (!execution.Token.IsCancellationRequested)
                        { throw new TimeoutException("O tempo limite para preparar a janela e aguardar o carregamento foi excedido."); }
                        break;
                    }
                    case "ReadScreenText":
                        if (!WorkflowWindowBoundsPolicy.TryParse(step.WindowBounds, out var ocrBounds))
                            throw new InvalidOperationException("Selecione uma região válida para leitura de texto.");
                        workflowVariables[step.VariableName] = await WorkflowVisualAutomation.ReadTextAsync(ocrBounds, execution.Token);
                        break;
                    case "Repeat":
                    case "ForEach":
                        stepIndex = loops.Begin(step, executedIndex, loopPairs[executedIndex],
                            ExpandWorkflowVariables(step.Value, workflowVariables), workflowVariables) - 1;
                        break;
                    case "EndLoop":
                        stepIndex = loops.End(executedIndex, workflowVariables) - 1;
                        break;
                    case "PromptVariable":
                        var prompt = ExpandWorkflowVariables(step.Value, workflowVariables);
                        var enteredValue = PromptWorkflowValue(shortcut.Name, prompt);
                        if (enteredValue is null)
                            throw new OperationCanceledException("A solicitação de valor foi cancelada; o workflow foi interrompido.");
                        workflowVariables[step.VariableName] = enteredValue;
                        break;
                    case "SetVariable":
                        if (execution.SecretNames.Any(name => step.Value.Contains("{{" + name + "}}", StringComparison.OrdinalIgnoreCase)))
                            execution.SecretNames.Add(step.VariableName);
                        workflowVariables[step.VariableName] = ExpandWorkflowVariables(step.Value, workflowVariables);
                        break;
                    case "ListenVoice":
                        ShowJeyProcessingNotification($"Aguardando resposta por voz · até {step.TimeoutMilliseconds / 1000d:0.#} s");
                        try
                        {
                            workflowVariables[step.VariableName] = await ListenForWorkflowVoiceResponseAsync(step.TimeoutMilliseconds, execution.Token) ?? string.Empty;
                        }
                        finally { CloseJeyProcessingNotification(); }
                        break;
                    case "JmdCommand":
                        switch (step.Value)
                        {
                            case "ShowAbout":
                                ShowAboutPage();
                                break;
                            case "CheckUpdates":
                                workflowVariables[step.VariableName] = await CheckForUpdatesAsync(installWhenAvailable: false);
                                break;
                            case "InstallUpdate":
                                if (isTestExecution)
                                    SetStatus("No teste do workflow, a etapa de instalação foi ignorada.", true);
                                else
                                    await InstallUpdateAsync();
                                break;
                            default:
                                throw new InvalidOperationException("A ação do JMD desta etapa não é compatível.");
                        }
                        break;
                    case "RunCommand":
                        if (!IsWorkflowInvokableJmdCommand(step.Value))
                            throw new InvalidOperationException("O comando selecionado não pode ser chamado por um workflow.");
                        if (_settings.DisabledCommands.Contains(step.Value))
                            throw new InvalidOperationException("Ative o comando selecionado em Gerenciar atalhos antes de usá-lo no workflow.");
                        if (!await HandleHotkeyAsync(step.Value, targetWindow: activeWorkflowWindow, workflowCommand: true))
                            throw new InvalidOperationException("O comando do JMD não foi concluído.");
                        break;
                    case "CallWorkflow":
                        var calledWorkflow = _settings.CustomShortcuts.FirstOrDefault(candidate => candidate.Id == step.Value)
                            ?? throw new InvalidOperationException("O workflow chamado não existe mais.");
                        if (!WorkflowCallMappingPolicy.TryParse(step.InputMappings, out var inputMappings) ||
                            !WorkflowCallMappingPolicy.TryParse(step.OutputMappings, out var outputMappings))
                            throw new InvalidOperationException("Os mapeamentos de entrada ou saída do workflow estão inválidos.");
                        var calledVariables = new Dictionary<string, string>(workflowVariables, StringComparer.OrdinalIgnoreCase);
                        foreach (var mapping in inputMappings)
                        {
                            calledVariables[mapping.Target] = ExpandWorkflowVariables(mapping.Source, workflowVariables);
                            if (execution.SecretNames.Any(name => mapping.Source.Contains("{{" + name + "}}", StringComparison.OrdinalIgnoreCase)))
                                execution.SecretNames.Add(mapping.Target);
                        }
                        var previousParentWindow = _previousWindow;
                        _previousWindow = activeWorkflowWindow;
                        bool calledWorkflowSucceeded;
                        try
                        {
                            calledWorkflowSucceeded = await RunCustomWorkflowAsync(calledWorkflow, dynamicVariables: calledVariables,
                                isTestExecution: isTestExecution, sharedWorkflowVariables: calledVariables, workflowCallStack: activeCallStack, execution: execution);
                        }
                        finally { _previousWindow = previousParentWindow; }
                        if (!calledWorkflowSucceeded)
                            throw new InvalidOperationException($"O workflow chamado ‘{calledWorkflow.Name}’ falhou.");
                        if (calledWorkflow.Steps.Any(childStep => IsWorkflowLaunchAction(childStep.Action)))
                            activeWorkflowWindow = WorkflowWindowAutomation.FindForegroundWindow()?.Handle ?? activeWorkflowWindow;
                        activeWorkflowWindow = execution.WindowHandle != IntPtr.Zero ? execution.WindowHandle : activeWorkflowWindow;
                        foreach (var mapping in outputMappings)
                        {
                            if (!Regex.IsMatch(mapping.Source, "^[A-Za-z][A-Za-z0-9_]{0,39}$"))
                                throw new InvalidOperationException("O nome de uma variável de saída do workflow chamado é inválido.");
                            workflowVariables[mapping.Target] = calledVariables.TryGetValue(mapping.Source, out var outputValue) ? outputValue : string.Empty;
                            if (execution.SecretNames.Contains(mapping.Source)) execution.SecretNames.Add(mapping.Target);
                        }
                        break;
                    case "CopyText":
                        System.Windows.Clipboard.SetText(ExpandWorkflowVariables(step.Value, workflowVariables));
                        break;
                    case "CopyHyperlink":
                        var hyperlinkUrl = ExpandWorkflowVariables(step.Value, workflowVariables);
                        if (!Uri.TryCreate(hyperlinkUrl, UriKind.Absolute, out var hyperlinkUri) || hyperlinkUri.Scheme is not ("http" or "https"))
                            throw new InvalidOperationException($"O endereço do hiperlink não é uma URL http ou https válida: {hyperlinkUrl}");
                        var hyperlinkLabel = ExpandWorkflowVariables(step.DisplayText, workflowVariables);
                        var clipboardData = new System.Windows.DataObject();
                        clipboardData.SetText(hyperlinkLabel, System.Windows.TextDataFormat.UnicodeText);
                        var htmlLink = $"<a href=\"{System.Net.WebUtility.HtmlEncode(hyperlinkUri.AbsoluteUri)}\">{System.Net.WebUtility.HtmlEncode(hyperlinkLabel)}</a>";
                        clipboardData.SetData(System.Windows.DataFormats.Html, SnippetEditorWindow.BuildClipboardHtml(htmlLink));
                        System.Windows.Clipboard.SetDataObject(clipboardData, true);
                        break;
                    case "PasteClipboard":
                        if (activeWorkflowWindow != IntPtr.Zero) WorkflowWindowAutomation.Activate(activeWorkflowWindow);
                        if (!_keyboard.SendPaste())
                            throw new InvalidOperationException("Não foi possível colar o conteúdo da área de transferência.");
                        break;
                    case "Open":
                    case "OpenProgram":
                    case "OpenUrl":
                        var commandVariables = workflowVariables;
                        var expectedUrl = step.Action == "OpenUrl" ||
                            step.Action == "Open" && WorkflowLaunchTargetPolicy.IsUrlTarget(step.Value);
                        var openTarget = ExpandWorkflowVariables(step.Value, commandVariables,
                            urlEncodeValues: expectedUrl);
                        openTarget = Environment.ExpandEnvironmentVariables(openTarget);
                        if (!WorkflowCommandLinePolicy.TryParse(openTarget, out var executable, out var arguments))
                            throw new InvalidOperationException($"Programa ou URL inválido: {openTarget}");
                        var isUrl = Uri.TryCreate(executable, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
                        if (step.Action == "OpenUrl" && !isUrl)
                            throw new InvalidOperationException($"Endereço URL inválido: {openTarget}");
                        if (step.Action == "OpenProgram" && isUrl)
                            throw new InvalidOperationException("Informe um programa na etapa Abrir programa; para endereços, use Abrir URL.");
                        var workingDirectory = string.Empty;
                        if (!isUrl && Path.GetExtension(executable).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                        {
                            var shortcutTarget = WindowsShortcutResolver.Resolve(executable);
                            if (!WorkflowCommandLinePolicy.TryParseArguments(shortcutTarget.Arguments, out var shortcutArguments))
                                throw new InvalidOperationException($"O atalho ‘{Path.GetFileName(executable)}’ possui argumentos inválidos.");
                            arguments = WorkflowArgumentPolicy.Combine(shortcutArguments, arguments);
                            executable = shortcutTarget.TargetPath;
                            workingDirectory = shortcutTarget.WorkingDirectory;
                            isUrl = Uri.TryCreate(executable, UriKind.Absolute, out uri) && uri.Scheme is "http" or "https";
                        }
                        var targetProcessName = isUrl ? string.Empty : Path.GetFileNameWithoutExtension(executable);
                        var argumentDetails = arguments.Count == 0
                            ? "(nenhum)"
                            : string.Join(Environment.NewLine, arguments.Select((argument, index) => $"[{index + 1}] {argument}"));
                        currentStepExecutionDetails = $"Alvo interpolado: {openTarget}\nExecutável: {executable}\nDiretório de trabalho: {(string.IsNullOrWhiteSpace(workingDirectory) ? "(padrão do Windows)" : workingDirectory)}\nArgumentos preparados:\n{argumentDetails}";
                        Process? startedProcess = null;
                        if (firstLaunch && shortcut.FocusIfAlreadyOpen && TryFocusExistingTarget(openTarget))
                        {
                            currentStepExecutionDetails += "\nO aplicativo já estava aberto; nenhum argumento foi enviado a um novo processo.";
                            await Task.Delay(step.DelayMilliseconds > 0 ? step.DelayMilliseconds : 100, execution.Token);
                        }
                        else
                        {
                            ProcessStartInfo startInfo;
                            if (isUrl && !string.IsNullOrWhiteSpace(step.ChromeProfileDirectory))
                            {
                                if (!ChromeProfileService.IsProfileAvailable(step.ChromeProfileDirectory))
                                    throw new InvalidOperationException($"O perfil de Chrome '{step.ChromeProfileDirectory}' não está disponível neste computador.");
                                var chromeExecutable = ChromeProfileService.FindChromeExecutable();
                                if (chromeExecutable is null)
                                    throw new InvalidOperationException("Não foi possível localizar o Google Chrome para abrir o perfil escolhido.");
                                startInfo = new ProcessStartInfo(chromeExecutable) { UseShellExecute = false };
                                startInfo.ArgumentList.Add($"--profile-directory={step.ChromeProfileDirectory}");
                                startInfo.ArgumentList.Add(executable);
                                foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
                            }
                            else
                            {
                                startInfo = new ProcessStartInfo
                                {
                                    FileName = executable,
                                    WorkingDirectory = workingDirectory,
                                    UseShellExecute = isUrl
                                };
                                if (isUrl)
                                    startInfo.Arguments = WorkflowCommandLinePolicy.JoinArguments(arguments);
                                else
                                    foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
                            }
                            try
                            {
                                startedProcess = Process.Start(startInfo);
                                if (startedProcess is null)
                                    throw new InvalidOperationException("O Windows não iniciou o aplicativo ou endereço.");
                                currentStepExecutionDetails = currentStepExecutionDetails.Replace("Argumentos preparados:", "Argumentos enviados:", StringComparison.Ordinal);
                            }
                            catch (System.ComponentModel.Win32Exception exception) when (!isUrl && IsElevationRequiredError(exception.NativeErrorCode))
                            {
                                var answer = MessageBox.Show(this,
                                    $"O Windows informou que ‘{executable}’ precisa de mais permissões. Quer tentar executá-lo como administrador? O Windows pedirá confirmação.",
                                    "Permissão necessária", MessageBoxButton.YesNo, MessageBoxImage.Question);
                                if (answer != MessageBoxResult.Yes)
                                    throw new OperationCanceledException("A execução com permissões elevadas foi recusada. O workflow foi interrompido.", exception);

                                var elevatedStartInfo = new ProcessStartInfo
                                {
                                    FileName = executable,
                                    Arguments = WorkflowCommandLinePolicy.JoinArguments(arguments),
                                    WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory)
                                        ? workingDirectory
                                        : Path.IsPathRooted(executable) ? Path.GetDirectoryName(executable) ?? string.Empty : string.Empty,
                                    UseShellExecute = true,
                                    Verb = "runas"
                                };
                                try
                                {
                                    startedProcess = Process.Start(elevatedStartInfo);
                                    if (startedProcess is null)
                                        throw new InvalidOperationException("O Windows não iniciou o aplicativo com permissões elevadas.");
                                    currentStepExecutionDetails = currentStepExecutionDetails.Replace("Argumentos preparados:", "Argumentos enviados:", StringComparison.Ordinal);
                                }
                                catch (System.ComponentModel.Win32Exception elevationException) when (elevationException.NativeErrorCode == 1223)
                                {
                                    throw new OperationCanceledException("O pedido de permissão do Windows foi cancelado. O workflow foi interrompido.", elevationException);
                                }
                            }
                            launchedProgram = true;
                            await Task.Delay(step.DelayMilliseconds > 0 ? step.DelayMilliseconds : 1000, execution.Token);
                        }
                        var launchedWindow = startedProcess is not null
                            ? WorkflowWindowAutomation.FindWindowByProcessId((int)startedProcess.Id)
                            : null;
                        if (launchedWindow is null && targetProcessName.Length > 0)
                            launchedWindow = WorkflowWindowAutomation.FindWindow(byProcess: true, targetProcessName);
                        if (!string.IsNullOrWhiteSpace(step.MonitorDeviceName))
                        {
                            if (launchedWindow is null && startedProcess is not null)
                                launchedWindow = await WorkflowWindowAutomation.WaitForProcessWindowAsync((int)startedProcess.Id, 10000, execution.Token);
                            if (launchedWindow is null && targetProcessName.Length > 0)
                                launchedWindow = await WorkflowWindowAutomation.WaitForWindowAsync($"process:{targetProcessName}", 10000, execution.Token);
                            if (launchedWindow is null && isUrl)
                                launchedWindow = WorkflowWindowAutomation.FindForegroundWindow();
                            if (launchedWindow is null)
                                throw new TimeoutException($"Não encontrei a janela do aplicativo {targetProcessName} para movê-la ao monitor escolhido.");
                            PlaceWindowOnMonitor(launchedWindow.Handle, step.MonitorDeviceName);
                            WorkflowWindowAutomation.Activate(launchedWindow.Handle);
                        }
                        activeWorkflowWindow = launchedWindow?.Handle ?? WorkflowWindowAutomation.FindForegroundWindow()?.Handle ?? activeWorkflowWindow;
                        startedProcess?.Dispose();
                        firstLaunch = false;
                        break;
                    case "Key":
                        if (!TryGetWorkflowKey(step.Value, out var virtualKey))
                            throw new InvalidOperationException($"Tecla inválida: {step.Value}.");
                        if (!WorkflowRepeatPolicy.IsValidCount(step.RepeatCount))
                            throw new InvalidOperationException($"A repetição da tecla deve ficar entre {WorkflowRepeatPolicy.MinimumCount} e {WorkflowRepeatPolicy.MaximumCount} vezes.");
                        for (var repetition = 0; repetition < step.RepeatCount; repetition++)
                        {
                            if (!_keyboard.SendVirtualKey(virtualKey))
                                throw new InvalidOperationException($"Não foi possível pressionar a tecla {step.Value} (repetição {repetition + 1} de {step.RepeatCount}).");
                        }
                        break;
                    case "Shortcut":
                        if (!ShortcutParser.TryParse(step.Value, out var recordedShortcut, out _) || recordedShortcut is null ||
                            !_keyboard.SendShortcut(recordedShortcut))
                            throw new InvalidOperationException($"Não foi possível executar o atalho {step.Value}.");
                        break;
                    case "ClickControl":
                    case "SetControlValue":
                        activeWorkflowWindow = GetWorkflowWindow(activeWorkflowWindow);
                        var semanticTarget = ExpandWorkflowVariables(step.Value, workflowVariables);
                        if (activeWorkflowWindow == IntPtr.Zero || !WorkflowWindowAutomation.Activate(activeWorkflowWindow))
                            throw new InvalidOperationException("A janela da etapa não está disponível.");
                        if (step.WaitForTarget && !await WaitForWorkflowControlAsync(semanticTarget, activeWorkflowWindow, step.TimeoutMilliseconds, execution.Token, requireEnabled: true))
                            throw new TimeoutException($"O controle ‘{semanticTarget}’ não ficou disponível em {step.TimeoutMilliseconds} ms.");
                        var semanticSucceeded = step.Action == "ClickControl"
                            ? _focusedText.ClickWorkflowControl(semanticTarget, activeWorkflowWindow)
                            : _focusedText.SetWorkflowControlValue(semanticTarget,
                                step.RecordedLiteral ? step.DisplayText : ExpandWorkflowVariables(step.DisplayText, workflowVariables), activeWorkflowWindow);
                        if (!semanticSucceeded)
                            throw new InvalidOperationException($"O controle ‘{semanticTarget}’ não está disponível ou não é único nesta janela. Revise o alvo no Workflow Studio.");
                        break;
                    case "Type":
                        var textToType = step.RecordedLiteral ? step.Value : ExpandWorkflowVariables(step.Value, workflowVariables);
                        if (string.IsNullOrEmpty(textToType) || !_keyboard.SendUnicodeText(textToType))
                            throw new InvalidOperationException("Não foi possível digitar o texto da etapa.");
                        break;
                    case "Speak":
                        var textToSpeak = ExpandWorkflowVariables(step.Value, workflowVariables);
                        await WorkflowSpeechService.SpeakAsync(textToSpeak);
                        break;
                    case "ReadControl":
                        var readIdentifier = ExpandWorkflowVariables(step.Value, workflowVariables);
                        activeWorkflowWindow = GetWorkflowWindow(activeWorkflowWindow);
                        if (step.WaitForTarget && activeWorkflowWindow != IntPtr.Zero &&
                            !await WaitForWorkflowControlAsync(readIdentifier, activeWorkflowWindow, step.TimeoutMilliseconds, execution.Token))
                            throw new TimeoutException($"O controle ‘{readIdentifier}’ não ficou disponível em {step.TimeoutMilliseconds} ms.");
                        var readObservation = activeWorkflowWindow == IntPtr.Zero ? null : _focusedText.FindControlObservation(readIdentifier, activeWorkflowWindow);
                        if (readObservation is null || readObservation.IsOffscreen || string.IsNullOrWhiteSpace(readObservation.Value))
                            throw new InvalidOperationException($"Não encontrei texto acessível no controle ‘{readIdentifier}’.");
                        workflowVariables[step.VariableName] = readObservation.Value.Trim();
                        currentStepExecutionDetails = $"Controle lido: {readIdentifier}\nTexto capturado: {readObservation.Value.Trim()}";
                        break;
                    case "Notify":
                        var notificationText = ExpandWorkflowVariables(step.Value, workflowVariables);
                        Notify(shortcut.Name, notificationText, true, forceJmdNotification: true);
                        currentStepExecutionDetails = $"Notificação: {notificationText}";
                        break;
                    case "Focus":
                        var controlName = ExpandWorkflowVariables(step.Value, workflowVariables);
                        if (activeWorkflowWindow != IntPtr.Zero) WorkflowWindowAutomation.Activate(activeWorkflowWindow);
                        if (step.WaitForTarget && !await WaitForWorkflowControlAsync(controlName, activeWorkflowWindow, step.TimeoutMilliseconds, execution.Token, requireEnabled: true))
                            throw new TimeoutException($"O controle ‘{controlName}’ não ficou disponível em {step.TimeoutMilliseconds} ms.");
                        if (!_focusedText.FocusControlByName(controlName, activeWorkflowWindow))
                            throw new InvalidOperationException($"Não encontrei um campo ou botão acessível com o nome ou AutomationId ‘{controlName}’. Se o inspetor mostrar apenas Chrome Legacy Window, o aplicativo não expôs os controles internos à Automação do Windows; nesse caso, avance até o campo usando etapas Pressionar tecla (Tab/Shift+Tab).");
                        break;
                    case "Wait":
                        if (!int.TryParse(step.Value, out var waitMilliseconds) || waitMilliseconds is < 1 or > 60000)
                            throw new InvalidOperationException("A etapa de espera deve ter entre 1 e 60000 ms.");
                        await Task.Delay(waitMilliseconds, execution.Token);
                        break;
                    case "WaitWindow":
                        var windowTarget = ExpandWorkflowVariables(step.Value, workflowVariables);
                        var foundWindow = await WorkflowWindowAutomation.WaitForWindowAsync(windowTarget, step.TimeoutMilliseconds, execution.Token);
                        if (foundWindow is null)
                            throw new TimeoutException($"A janela ‘{windowTarget}’ não apareceu em {step.TimeoutMilliseconds} ms.");
                        activeWorkflowWindow = foundWindow.Handle;
                        WorkflowWindowAutomation.Activate(activeWorkflowWindow);
                        break;
                    case "WaitControl":
                        var controlIdentifier = ExpandWorkflowVariables(step.Value, workflowVariables);
                        activeWorkflowWindow = GetWorkflowWindow(activeWorkflowWindow);
                        if (activeWorkflowWindow == IntPtr.Zero || !await WaitForWorkflowControlAsync(controlIdentifier, activeWorkflowWindow, step.TimeoutMilliseconds, execution.Token))
                            throw new TimeoutException($"O controle ‘{controlIdentifier}’ não apareceu em {step.TimeoutMilliseconds} ms.");
                        break;
                    case "IfControl":
                    case "IfVariable":
                        bool conditionMatches;
                        if (step.Action == "IfVariable")
                        {
                            workflowVariables.TryGetValue(step.Value, out var variableValue);
                            Enum.TryParse<WorkflowVariableCondition>(step.ControlCondition, true, out var variableCondition);
                            conditionMatches = WorkflowVariableConditionPolicy.Matches(variableValue, variableCondition,
                                ExpandWorkflowVariables(step.ExpectedControlValue, workflowVariables));
                        }
                        else
                        {
                        var conditionalIdentifier = ExpandWorkflowVariables(step.Value, workflowVariables);
                        activeWorkflowWindow = GetWorkflowWindow(activeWorkflowWindow);
                        Enum.TryParse<WorkflowControlCondition>(step.ControlCondition, true, out var condition);
                        var observation = activeWorkflowWindow == IntPtr.Zero ? null : _focusedText.FindControlObservation(conditionalIdentifier, activeWorkflowWindow);
                        conditionMatches = WorkflowControlConditionPolicy.Matches(condition, observation is not null,
                            observation?.IsEnabled == true, observation?.IsOffscreen == true, observation?.IsChecked,
                            observation?.Value, ExpandWorkflowVariables(step.ExpectedControlValue, workflowVariables),
                            activeWorkflowWindow != IntPtr.Zero,
                            WorkflowWindowAutomation.IsVisibleWindow(activeWorkflowWindow),
                            WorkflowWindowAutomation.IsForegroundWindow(activeWorkflowWindow));
                        }
                        var nextStepIndex = WorkflowControlFlowPolicy.NextStepIndexAfterCondition(workflowStepIds,
                            stepIndex, conditionMatches, step.UseExplicitControlTargets, step.TrueTargetStepId,
                            step.FalseTargetStepId, step.SkipStepsWhenFalse);
                        if (nextStepIndex != stepIndex + 1) stepIndex = nextStepIndex - 1;
                        break;
                    case "Jump":
                        stepIndex = WorkflowControlFlowPolicy.NextStepIndexAfterJump(workflowStepIds,
                            stepIndex, step.JumpTargetStepId) - 1;
                        break;
                    case "Click":
                        if (!WorkflowRelativePoint.TryParse(step.Value, out var clickPoint) ||
                            !WorkflowMouseActionPolicy.TryParse(step.MouseAction, out var mouseAction))
                            throw new InvalidOperationException("Posição ou ação de mouse inválida.");
                        activeWorkflowWindow = GetWorkflowWindow(activeWorkflowWindow);
                        if (activeWorkflowWindow == IntPtr.Zero || !WorkflowWindowAutomation.Activate(activeWorkflowWindow) ||
                            !WorkflowWindowAutomation.TryClick(activeWorkflowWindow, clickPoint, mouseAction))
                            throw new InvalidOperationException("Não foi possível clicar na posição da janela ativa.");
                        break;
                    case "PositionWindow":
                    case "MaximizeWindow":
                    case "ResizeWindow":
                        var repositionTarget = ExpandWorkflowVariables(step.Value, workflowVariables);
                        WorkflowWindow? targetWindow;
                        if (string.IsNullOrWhiteSpace(repositionTarget))
                        {
                            var handle = GetWorkflowWindow(activeWorkflowWindow);
                            targetWindow = handle == IntPtr.Zero ? null : WorkflowWindowAutomation.FindWindowByHandle(handle);
                        }
                        else
                        {
                            var parsedTarget = WorkflowWindowTargetPolicy.Parse(repositionTarget);
                            targetWindow = WorkflowWindowAutomation.FindWindow(parsedTarget.IsProcess, parsedTarget.Value);
                        }
                        if (targetWindow is null) throw new InvalidOperationException($"Não encontrei a janela ‘{repositionTarget}’ para reposicioná-la.");
                        if (step.Action == "MaximizeWindow")
                        {
                            if (!WorkflowWindowAutomation.Maximize(targetWindow.Handle))
                                throw new InvalidOperationException("O Windows não aceitou maximizar a janela.");
                            activeWorkflowWindow = targetWindow.Handle;
                            WorkflowWindowAutomation.Activate(activeWorkflowWindow);
                            break;
                        }
                        if (step.Action == "ResizeWindow")
                        {
                            if (!WorkflowWindowBoundsPolicy.TryParse(step.WindowBounds, out var requestedBounds))
                                throw new InvalidOperationException("Use X,Y,largura,altura em pixels, com largura e altura positivas.");
                            if (!WorkflowWindowAutomation.MoveAndResize(targetWindow.Handle, requestedBounds))
                                throw new InvalidOperationException("O Windows não aceitou mover e redimensionar a janela.");
                            activeWorkflowWindow = targetWindow.Handle;
                            WorkflowWindowAutomation.Activate(activeWorkflowWindow);
                            break;
                        }
                        var screen = string.IsNullOrWhiteSpace(step.MonitorDeviceName)
                            ? FormsScreen.FromHandle(targetWindow.Handle)
                            : FormsScreen.AllScreens.FirstOrDefault(candidate => candidate.DeviceName.Equals(step.MonitorDeviceName, StringComparison.OrdinalIgnoreCase));
                        if (screen is null) throw new InvalidOperationException($"O monitor ‘{step.MonitorDeviceName}’ não está conectado.");
                        if (!WorkflowWindowAutomation.TryGetBounds(targetWindow.Handle, out var windowBounds))
                            throw new InvalidOperationException("Não foi possível consultar o tamanho atual da janela.");
                        var newBounds = WorkflowMonitorPlacementPolicy.CenterAndClamp(screen.Bounds, windowBounds.Size);
                        if (!WorkflowWindowAutomation.MoveAndResize(targetWindow.Handle, newBounds))
                            throw new InvalidOperationException("O Windows não aceitou reposicionar a janela.");
                        activeWorkflowWindow = targetWindow.Handle;
                        WorkflowWindowAutomation.Activate(activeWorkflowWindow);
                        break;
                    default:
                        throw new InvalidOperationException("O workflow contém uma etapa desconhecida.");
                }

                if (step.Action is not ("Wait" or "Open" or "OpenProgram" or "OpenUrl") && step.DelayMilliseconds > 0)
                    await Task.Delay(Math.Clamp(step.DelayMilliseconds, 1, 60000), execution.Token);
                workflowExecutionDetails.Add($"Etapa {currentStepNumber}: {currentStepDescription} — concluída" +
                    (string.IsNullOrWhiteSpace(currentStepExecutionDetails) ? string.Empty : $"\n{currentStepExecutionDetails}"));
                execution.WindowHandle = activeWorkflowWindow;
                execution.Report(step, executedIndex, "succeeded", stepWatch.ElapsedMilliseconds, "Concluída.", workflowVariables);
                break;
                }
                catch (Exception exception) when (exception is not OperationCanceledException && attempt < Math.Clamp(step.RetryCount, 0, 10))
                {
                    execution.Report(step, executedIndex, "retrying", stepWatch.ElapsedMilliseconds,
                        $"Tentativa {attempt + 1} falhou: {exception.Message}", workflowVariables);
                    await Task.Delay(500, execution.Token);
                }
                }

            }
            var searchFilterNote = voiceCommand is null && matchedPhrase is not null && _commandExecutionContext.Value is null
                ? $"Filtro Jey: {matchedPhrase}"
                : string.Empty;
            RecordActionHistory($"{(isTestExecution ? "Testar" : "Executar")} {shortcut.Name}", string.Empty, searchFilterNote, voiceCommand,
                details: string.Join(Environment.NewLine + Environment.NewLine, workflowExecutionDetails));
            if (!isTestExecution) Notify("JMD", $"Workflow concluído: {shortcut.Name}.", true);
            return true;
        }
        catch (Exception exception)
        {
            if (currentStep is not null)
                execution.Report(currentStep, currentStepNumber - 1, exception is OperationCanceledException ? "stopped" : "failed",
                    stepWatch.ElapsedMilliseconds, exception.Message, executionVariables ?? new Dictionary<string, string>());
            if (exception is not OperationCanceledException)
                CriticalErrorLog.Write($"Workflow {shortcut.Name} · {currentStepDescription}", exception);
            var focusRestored = !launchedProgram && restoreInitialFocus?.Invoke() == true;
            workflowExecutionDetails.Add($"Etapa {currentStepNumber}: {currentStepDescription} — falhou: {exception.Message}" +
                (string.IsNullOrWhiteSpace(currentStepExecutionDetails) ? string.Empty : $"\n{currentStepExecutionDetails}"));
            var failureDetails = $"{currentStepDescription}: {exception.Message}" +
                                 (focusRestored ? " O foco anterior foi restaurado." : string.Empty);
            if (voiceCommand?.MatchedPhrase is { Length: > 0 } voicePhrase)
                failureDetails += $" Filtro Jey: {voicePhrase}";
            else if (matchedPhrase is not null && _commandExecutionContext.Value is null)
                failureDetails += $" Filtro Jey: {matchedPhrase}";
            RecordActionHistory($"{(isTestExecution ? "Testar" : "Executar")} {shortcut.Name}", string.Empty, string.Empty,
                voiceCommand, isFailure: true, failureDetails: failureDetails,
                details: string.Join(Environment.NewLine + Environment.NewLine, workflowExecutionDetails));
            SetStatus($"Workflow interrompido ({shortcut.Name}): {exception.Message}", false, failureDetails);
            return false;
        }
        finally
        {
            executionOverlay?.Close();
            if (ownsExecution) execution.Dispose();
        }
    }

    private async Task<string?> ListenForWorkflowVoiceResponseAsync(int timeoutMilliseconds, CancellationToken cancellationToken = default)
    {
        var service = _voiceWakeWord;
        var ownsService = service is null;
        if (service is null)
        {
            service = new VoiceWakeWordService(
                _settings.JeyPortugueseModel,
                _settings.JeyEnglishModel,
                _settings.JeyWakeWordClosedGrammarEnabled,
                _settings.JeyWakeWordMinimumConfidencePercent,
                _settings.JeyCommandClosedGrammarEnabled,
                _settings.JeyCommandMinimumConfidencePercent,
                _settings.JeyAdditionalWakeWords);
            try { service.Start(); }
            catch
            {
                service.Dispose();
                throw;
            }
        }
        try { return await service.ListenForWorkflowResponseAsync(timeoutMilliseconds, cancellationToken); }
        finally
        {
            if (ownsService) service.Dispose();
        }
    }

    private static bool IsElevationRequiredError(int nativeErrorCode)
        => nativeErrorCode is 5 or 740 or 1314;

    private IntPtr GetWorkflowWindow(IntPtr preferred)
    {
        if (preferred != IntPtr.Zero) return preferred;
        var foreground = WorkflowWindowAutomation.FindForegroundWindow();
        return foreground is not null && foreground.ProcessId != Environment.ProcessId ? foreground.Handle : _previousWindow;
    }

    private async Task<bool> WaitForWorkflowControlAsync(string identifier, IntPtr window, int timeoutMilliseconds, CancellationToken cancellationToken = default, bool requireEnabled = false)
    {
        var timeout = Stopwatch.StartNew();
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = _focusedText.FindControlObservation(identifier, window);
            if (observation is not null && !observation.IsOffscreen && (!requireEnabled || observation.IsEnabled)) return true;
            await Task.Delay(100, cancellationToken);
        } while (timeout.ElapsedMilliseconds < timeoutMilliseconds);
        return false;
    }

    private static void PlaceWindowOnMonitor(IntPtr window, string deviceName)
    {
        var screen = FormsScreen.AllScreens.FirstOrDefault(candidate =>
            candidate.DeviceName.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
        if (screen is null) throw new InvalidOperationException($"O monitor ‘{deviceName}’ não está conectado.");
        if (!WorkflowWindowAutomation.TryGetBounds(window, out var currentBounds))
            throw new InvalidOperationException("Não foi possível consultar o tamanho atual da janela.");
        var bounds = WorkflowMonitorPlacementPolicy.CenterAndClamp(screen.Bounds, currentBounds.Size);
        if (!WorkflowWindowAutomation.MoveAndResize(window, bounds))
            throw new InvalidOperationException("O Windows não aceitou mover o aplicativo ao monitor selecionado.");
    }

    private static bool TryGetWorkflowKey(string value, out ushort virtualKey)
    {
        virtualKey = 0;
        var keyName = value.Trim() switch { "Backspace" => nameof(Key.Back), "Enter" => nameof(Key.Return), "Esc" => nameof(Key.Escape), "Up" => nameof(Key.Up), "Down" => nameof(Key.Down), "Left" => nameof(Key.Left), "Right" => nameof(Key.Right), var other => other };
        if (!Enum.TryParse<Key>(keyName, true, out var key) || key is Key.None or Key.System or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return false;
        var result = KeyInterop.VirtualKeyFromKey(key);
        if (result <= 0 || result > ushort.MaxValue) return false;
        virtualKey = (ushort)result;
        return true;
    }

    private string? PromptWorkflowValue(string workflowName, string prompt, bool multiline = false)
    {
        var window = new Window
        {
            Title = workflowName, Owner = this, Width = 420, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize, Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            ShowInTaskbar = false, Topmost = true
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = prompt, Foreground = Brushes.White, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var value = new System.Windows.Controls.TextBox
        {
            MinWidth = 360, MinHeight = multiline ? 100 : 0, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(9, 6, 9, 6), FontSize = 13, Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)), BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72))
        };
        panel.Children.Add(value);
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(49, 53, 63)), Foreground = Brushes.White, BorderThickness = new Thickness(0), IsCancel = true };
        var accept = new Button { Content = "Continuar", Padding = new Thickness(12, 6, 12, 6), Background = new SolidColorBrush(Color.FromRgb(180, 243, 106)), Foreground = new SolidColorBrush(Color.FromRgb(23, 25, 31)), BorderThickness = new Thickness(0), IsDefault = true, IsCancel = false };
        accept.Click += (_, _) => { window.DialogResult = true; window.Close(); };
        buttons.Children.Add(cancel); buttons.Children.Add(accept); panel.Children.Add(buttons);
        window.Content = panel;
        window.Loaded += (_, _) => value.Focus();
        return window.ShowDialog() == true ? value.Text : null;
    }

    private string ExpandWorkflowVariables(string text, IReadOnlyDictionary<string, string>? commandVariables = null,
        bool urlEncodeValues = false)
    {
        var now = DateTimeOffset.Now;
        var portuguese = CultureInfo.GetCultureInfo("pt-BR");
        return Regex.Replace(text, "\\{\\{([A-Za-z][A-Za-z0-9_]{0,39})\\}\\}", match =>
        {
            var variableName = match.Groups[1].Value;
            var value = WorkflowSpeechTemplatePolicy.TryResolve(variableName, now, portuguese, out var builtIn)
                ? builtIn
                : commandVariables is not null && commandVariables.TryGetValue(variableName, out var captured)
                ? captured
                : null;
            var variable = _settings.WorkflowVariables.FirstOrDefault(item => item.Name.Equals(variableName, StringComparison.OrdinalIgnoreCase));
            if (value is null && variable is null)
                throw new InvalidOperationException($"O valor {{{{{variableName}}}}} não foi capturado pela frase de voz e não está cadastrado como variável global.");
            value ??= variable!.IsSecret ? WorkflowVariableProtection.Unprotect(variable.ProtectedValue) : variable.Value;
            return urlEncodeValues ? Uri.EscapeDataString(value) : value;
        });
    }

    private static string DescribeCustomWorkflow(CustomShortcutEntry shortcut)
    {
        var count = shortcut.Steps?.Count ?? 0;
        if (count == 0 && !string.IsNullOrWhiteSpace(shortcut.Target)) count = 1;
        return count == 1 && !string.IsNullOrWhiteSpace(shortcut.Target) ? shortcut.Target : $"Workflow · {count} etapas";
    }

    private static bool TryFocusExistingTarget(string target)
    {
        var isUrl = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        if (isUrl)
        {
            var browserWindow = WorkflowWindowAutomation.FindBrowserWindowByUrl(uri!);
            return browserWindow is not null && WorkflowWindowAutomation.Activate(browserWindow.Handle);
        }

        var processName = string.Empty;
        if (WorkflowCommandLinePolicy.TryParse(target, out var executable, out var arguments))
        {
            // A command with parameters can identify a specific document or folder.
            // Focusing any existing window of the same executable would skip opening it.
            if (arguments.Count > 0) return false;
            processName = Path.GetFileNameWithoutExtension(executable);
        }
        if (processName.Length == 0) return false;
        var targetMatches = false;
        EnumWindows((window, parameter) =>
        {
            if (!IsWindowVisible(window)) return true;
            var details = ForegroundWindowDetails.Read(window);
            if (details is null) return true;
            if (!string.Equals(details.ApplicationName, processName, StringComparison.OrdinalIgnoreCase)) return true;
            ShowWindow(window, 9);
            targetMatches = SetForegroundWindowNative(window);
            return false;
        }, IntPtr.Zero);
        return targetMatches;
    }

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "ShowWindow")]
    private static extern bool ShowWindow(IntPtr window, int command);

    private async Task RestoreDraftAsync(VoiceCommandInvocation? voiceCommand = null)
    {
        if (_draftStack.Count == 0)
        {
            Notify("JMD", "A pilha de rascunhos está vazia. Você pode copiá-los pelo histórico.", false);
            return;
        }
        if (!await _keyboard.WaitForModifiersReleasedAsync()) return;
        var currentText = _focusedText.ReadText();
        if (currentText is null)
        {
            Notify("JMD", "O campo ativo não permite ler o texto atual.", false);
            return;
        }
        if (!_draftStack.TryPop(out var draft) || draft is null) return;
        if (!await _focusedText.ReplaceAllAsync(draft, _clipboard))
        {
            if (!string.IsNullOrWhiteSpace(currentText))
            {
                _draftStack.Push(currentText);
                RecordActionHistory(DraftStack.SavedCommandName, string.Empty, currentText);
            }
            _draftStack.Push(draft);
            RecordActionHistory(DraftStack.SavedCommandName, string.Empty, draft);
            Notify("JMD", "Não foi possível inserir o rascunho no campo ativo.", false);
            return;
        }
        var historyId = RecordActionHistory(DraftStack.RestoredCommandName, string.Empty, draft, voiceCommand);
        if (!string.IsNullOrWhiteSpace(currentText))
        {
            _draftStack.Push(currentText);
            RecordActionHistory(DraftStack.SavedCommandName, string.Empty, currentText);
        }
        Notify("JMD", $"Rascunho restaurado ({_draftStack.Count} na pilha).", true, historyId);
    }

    private async Task<string?> CaptureFocusedSelectionAsync()
    {
        var previousContent = _clipboard.TryGetRichContent();
        var sequenceBeforeCopy = _clipboard.SequenceNumber;
        if (!_keyboard.SendCopy()) return null;
        await Task.Delay(60);
        var selectedText = _clipboard.SequenceNumber != sequenceBeforeCopy
            ? await _clipboard.TryGetTextAsync()
            : null;
        if (previousContent is not null) _clipboard.TrySetRichContent(previousContent);
        return selectedText;
    }

    private void ShortcutEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: ShortcutRow row, IsChecked: bool enabled }) return;
        row.Enabled = enabled;

        if (enabled)
        {
            _settings.DisabledCommands.Remove(row.Id);
            string? activationError;
            if (_navigation.IsEditingShortcuts)
            {
                row.Status = "Ativado ao sair das configurações";
                row.StatusBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106));
            }
            else if (IsJeyAction(row.Id) && string.IsNullOrWhiteSpace(GetShortcut(row.Id)))
            {
                _hotkeys?.Unregister(row.Id);
                row.Status = "Ativo por voz";
                row.StatusBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106));
            }
            else if (!ShortcutParser.TryParse(GetShortcut(row.Id), out var binding, out activationError))
            {
                row.Status = activationError ?? "Atalho inválido.";
                row.StatusBrush = new SolidColorBrush(Color.FromRgb(255, 145, 135));
            }
            else if (_hotkeys is null || !_hotkeys.TryRegister(row.Id, binding!, out activationError))
            {
                row.Status = activationError ?? "O gerenciador de atalhos ainda não está pronto.";
                row.StatusBrush = new SolidColorBrush(Color.FromRgb(255, 145, 135));
            }
            else
            {
                row.Status = "Ativo";
                row.StatusBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106));
            }
        }
        else
        {
            _settings.DisabledCommands.Add(row.Id);
            _hotkeys?.Unregister(row.Id);
            row.Status = "Desativado";
            row.StatusBrush = new SolidColorBrush(Color.FromRgb(150, 155, 167));
        }

        var saved = true;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            saved = false;
            SetStatus($"Estado alterado, mas não foi possível salvar: {exception.Message}", false);
        }
        UpdateVoiceCommandPhrases();
        RefreshCommandStatuses();
        RefreshShortcutStatuses();
        if (saved)
            SetStatus(enabled ? $"Comando ativado: {row.Name}" : $"Comando desativado: {row.Name}", true);
    }

    public void ShowPalette()
    {
        _navigation.ShowPalette();
        _hotkeysPausedForSettings = false;
        _hotkeysPausedForSearch = false;
        CommandsList.Visibility = Visibility.Visible;
        SettingsTabs.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Visible;
        SearchBox.Visibility = Visibility.Visible;
        ManageButton.Content = "Gerenciar atalhos";
        HistoryButton.Content = "Histórico";
        PageTitle.Text = "JMD";
        PageSubtitle.Text = "Ferramentas rápidas para desenvolvimento";
        RefreshCommandStatuses();
        SearchBox.Text = string.Empty;
        Show();
        WindowState = WindowState.Normal;
        Activate();
        RegisterConfiguredShortcuts(resetRegistrations: true);
        RefreshCommandStatuses();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        _hotkeysPausedForSearch = true;
        _hotkeys?.UnregisterAll();
    }

    private async Task<bool> CreateTodoTaskAsync(bool captureForegroundSelection = true)
    {
        RichClipboardContent? copiedContent = null;
        IReadOnlyList<string> selectedFiles = [];
        if (captureForegroundSelection)
        {
            var oldClipboard = _clipboard.TryGetRichContent();
            var modifiersReleased = await _keyboard.WaitForModifiersReleasedAsync();
            if (modifiersReleased && _previousWindow != IntPtr.Zero && _keyboard.GetForegroundWindow() == _previousWindow)
            {
                var clipboardSequenceBeforeCopy = _clipboard.SequenceNumber;
                if (_keyboard.SendCopy())
                {
                    await Task.Delay(180);
                    if (_clipboard.SequenceNumber != clipboardSequenceBeforeCopy)
                    {
                        copiedContent = _clipboard.TryGetRichContent();
                        try
                        {
                            if (System.Windows.Clipboard.ContainsFileDropList())
                                selectedFiles = System.Windows.Clipboard.GetFileDropList().Cast<string>().ToArray();
                        }
                        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException)
                        {
                            // Fall back to copied text if the selected files cannot be read from the clipboard.
                        }
                    }
                    if (oldClipboard is not null) _clipboard.TrySetRichContent(oldClipboard);
                }
            }
        }
        var capture = TodoTaskClipboardCapturePolicy.Resolve(copiedContent?.Text, copiedContent?.Html, selectedFiles);
        // Do not probe remote JMDs before showing the creation dialog. An offline peer can
        // take up to the HTTP timeout to fail, making the shortcut appear unresponsive.
        var availablePeers = _settings.DesktopPeers.ToArray();
        var dialog = new TodoTaskEditWindow(initialDescription: capture.Description, initialUrls: capture.Urls,
            initialAttachments: capture.Attachments, connectedPeers: availablePeers,
            suggestedTags: _todoTaskStore.GetSuggestedTags(), hideTagSuggestion: _todoTaskStore.HideTagSuggestion, availableTasks: _todoTasks.ToArray());
        if (!ShowTodoTaskDialog(dialog)) return false;
        if (dialog.TargetPeerId is { } targetPeerId)
        {
            var peer = availablePeers.FirstOrDefault(candidate => candidate.Id == targetPeerId);
            if (peer is null) return false;
            try
            {
                var remoteTask = await CreateRemoteTodoTaskAsync(peer, new TodoTaskApiTaskInput(dialog.TaskTitle, dialog.Description,
                    dialog.ReminderIntervalMinutes, dialog.CategoryColor, dialog.Urls, string.Empty, dialog.Checklist,
                    DateTimeOffset.Now, Tags: dialog.Tags, ScheduledReminderAt: dialog.ScheduledReminderAt,
                    IsCriticalReminder: dialog.IsCriticalReminder, ScheduledReminderSpecified: true,
                    IsRecurring: dialog.IsRecurring, RecurrenceInterval: dialog.RecurrenceInterval, RecurrenceUnit: dialog.RecurrenceUnit,
                    RecurrenceWeekdays: dialog.RecurrenceWeekdays, RecurrenceEndDate: dialog.RecurrenceEndDate,
                    RecurringReminderTime: dialog.RecurringReminderTime, RecurringReminderWeekdays: dialog.RecurringReminderWeekdays), dialog.Attachments);
                _todoTaskPanel?.RefreshRemoteTasksAsync();
                _discoveryStatusForTaskTransfer(peer.Name, remoteTask.Title);
                return true;
            }
            catch (TaskCanceledException)
            {
                MessageBox.Show($"O JMD {peer.Name} não respondeu dentro do limite de 45 segundos. Verifique se ele continua aberto e conectado à mesma rede.",
                    "Tempo esgotado ao criar tarefa", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException or CryptographicException)
            {
                MessageBox.Show($"Não foi possível criar a tarefa em {peer.Name}:\n{exception.Message}", "Não foi possível criar a tarefa", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }
        var task = FromTodoTaskEntry(_todoTaskStore.Create(dialog.TaskTitle, dialog.Description, DateTimeOffset.Now,
            dialog.ReminderIntervalMinutes, dialog.CategoryColor, dialog.Urls, dialog.Attachments));
        task.Checklist = dialog.Checklist.ToList();
        task.Tags = dialog.Tags.ToList();
        task.ScheduledReminderAt = dialog.ScheduledReminderAt;
        task.IsCriticalReminder = dialog.IsCriticalReminder;
        task.RecurringReminderTime = dialog.RecurringReminderTime;
        task.RecurringReminderWeekdays = dialog.RecurringReminderWeekdays.ToList();
        ApplyRecurrence(task, dialog);
        UpdateTodoTaskLinks(task, dialog.LinkedTaskIds);
        var attachmentErrors = OrganizeTodoTaskAttachments(task, dialog.Attachments);
        _todoTasks.Add(task);
        SaveTodoTasks();
        RecordTodoTaskChange("criada", task, $"Tarefa criada: {TodoTaskDisplay.Reference(task)} {task.Title}");
        _todoTaskPanel?.Refresh();
        ShowTodoTaskAttachmentErrors(attachmentErrors);
        return true;
    }

    private async Task AppendSelectionToTodoTaskAsync()
    {
        var sourceWindow = _previousWindow;
        var activeEditor = _activeTodoTaskEditWindow is { IsVisible: true } editor ? editor : null;
        var editorHandle = activeEditor is null ? IntPtr.Zero : new WindowInteropHelper(activeEditor).Handle;
        var sourceIsEditor = editorHandle != IntPtr.Zero && sourceWindow == editorHandle;
        if ((!sourceIsEditor && sourceWindow == IntPtr.Zero) || !await _keyboard.WaitForModifiersReleasedAsync() ||
            _keyboard.GetForegroundWindow() != sourceWindow)
        {
            Notify("Tarefas", "Selecione uma URL, um arquivo ou um texto em outro aplicativo e tente novamente.", false);
            return;
        }

        var oldClipboard = _clipboard.TryGetRichContent();
        var sequenceBeforeCopy = _clipboard.SequenceNumber;
        if (!sourceIsEditor && !_keyboard.SendCopy())
        {
            Notify("Tarefas", "Não foi possível copiar a seleção.", false);
            return;
        }
        if (!sourceIsEditor) await Task.Delay(180);
        RichClipboardContent? copiedContent = null;
        IReadOnlyList<string> selectedFiles = [];
        if (sourceIsEditor || _clipboard.SequenceNumber != sequenceBeforeCopy)
        {
            copiedContent = _clipboard.TryGetRichContent();
            try
            {
                if (System.Windows.Clipboard.ContainsFileDropList())
                    selectedFiles = System.Windows.Clipboard.GetFileDropList().Cast<string>().ToArray();
            }
            catch (Exception exception) when (exception is ExternalException or InvalidOperationException or ArgumentException)
            {
                // Use copied text if file-drop data is unavailable.
            }
        }
        if (oldClipboard is not null) _clipboard.TrySetRichContent(oldClipboard);

        var capture = TodoTaskClipboardCapturePolicy.Resolve(copiedContent?.Text, copiedContent?.Html, selectedFiles);
        if (string.IsNullOrWhiteSpace(capture.Description) && string.IsNullOrWhiteSpace(capture.Urls) && string.IsNullOrWhiteSpace(capture.Attachments))
        {
            Notify("Tarefas", "Nenhuma URL, anexo ou texto foi encontrado na seleção.", false);
            return;
        }

        if (activeEditor is not null)
        {
            var editorChanges = activeEditor.AppendCapturedContent(capture);
            if (editorChanges.Count == 0)
            {
                Notify("Tarefas", "Esse conteúdo já está na tarefa em edição.", false);
                return;
            }

            Notify("Tarefas", $"Conteúdo acrescentado à tarefa em edição: {string.Join(", ", editorChanges)}. Salve para aplicar.", true);
            return;
        }

        var activeTasks = _todoTasks.Where(task => task.CompletedAt is null).ToArray();
        if (activeTasks.Length == 0)
        {
            Notify("Tarefas", "Não há tarefas ativas para receber esse conteúdo.", false);
            return;
        }

        var historyEvents = _historyStore?.Search("Tarefa ") ?? [];
        var options = activeTasks.Select(task =>
        {
            var nextSameNumber = _todoTasks.Where(candidate => candidate.TaskNumber == task.TaskNumber && candidate.CreatedAt > task.CreatedAt)
                .Select(candidate => (DateTimeOffset?)candidate.CreatedAt).Min();
            var marker = $"Tarefa {task.TaskNumber})";
            var modifiedAt = historyEvents.Where(entry => entry.OccurredAt >= task.CreatedAt &&
                    (nextSameNumber is null || entry.OccurredAt < nextSameNumber.Value) &&
                    entry.CommandName.Contains(marker, StringComparison.Ordinal))
                .Select(entry => entry.OccurredAt).DefaultIfEmpty(task.CreatedAt).Max();
            return new TodoTaskPickerOption(task, modifiedAt);
        }).OrderByDescending(option => option.ModifiedAt).ThenByDescending(option => option.Task.CreatedAt).ToArray();
        var picker = new TodoTaskPickerWindow(options);
        if (!ShowTodoTaskDialog(picker) || picker.SelectedTask is not { } selectedTask) return;

        var changes = new List<string>();
        if (!string.IsNullOrWhiteSpace(capture.Description))
        {
            var description = AppendTaskText(selectedTask.Description, capture.Description);
            if (description != selectedTask.Description)
            {
                selectedTask.Description = description;
                changes.Add("texto acrescentado à descrição");
            }
        }
        if (!string.IsNullOrWhiteSpace(capture.Urls))
        {
            var urls = AppendTaskLines(selectedTask.Urls, capture.Urls);
            if (urls != selectedTask.Urls)
            {
                selectedTask.Urls = urls;
                changes.Add("URL adicionada");
            }
        }
        IReadOnlyList<string> attachmentErrors = [];
        if (!string.IsNullOrWhiteSpace(capture.Attachments))
        {
            var attachments = AppendTaskLines(selectedTask.Attachments, capture.Attachments);
            if (attachments != selectedTask.Attachments)
            {
                selectedTask.Attachments = attachments;
                attachmentErrors = OrganizeTodoTaskAttachments(selectedTask, attachments);
                changes.Add("anexo adicionado");
            }
        }

        if (changes.Count == 0)
        {
            Notify("Tarefas", "Esse conteúdo já está na tarefa selecionada.", false);
            return;
        }

        SaveTodoTasks();
        RecordTodoTaskChange("atualizada pela seleção", selectedTask,
            $"Conteúdo selecionado acrescentado à tarefa {TodoTaskDisplay.Reference(selectedTask)} {selectedTask.Title}: {string.Join(", ", changes)}.");
        _todoTaskPanel?.Refresh();
        ShowTodoTaskAttachmentErrors(attachmentErrors);
        Notify("Tarefas", $"Conteúdo acrescentado a {TodoTaskDisplay.Reference(selectedTask)} {selectedTask.Title}.", true);
    }

    private static string AppendTaskText(string existing, string addition)
    {
        var value = addition.Trim();
        if (string.IsNullOrWhiteSpace(value)) return existing;
        if (existing.Contains(value, StringComparison.Ordinal)) return existing;
        return string.IsNullOrWhiteSpace(existing) ? value : $"{existing.TrimEnd()}{Environment.NewLine}{Environment.NewLine}{value}";
    }

    private static string AppendTaskLines(string existing, string additions)
    {
        var lines = existing.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var known = lines.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lines.AddRange(additions.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(known.Add));
        return string.Join(Environment.NewLine, lines);
    }

    private void ShowTodoTaskPanel()
    {
        _todoTaskPanel ??= new TodoTaskPanelWindow(_todoTasks, (task, peerId) => CompleteTodoTask(task, peerId), CompleteTodoTaskWithSolution, SkipRecurringTodoTask, ShowTodoTaskHistory, EditTodoTask, DuplicateTodoTask, DeleteTodoTask,
            ReopenTodoTask, PauseTodoTask, UnpauseTodoTask, ToggleTodoTaskChecklist,
            async () => { await CreateTodoTaskAsync(); }, ShowTodoTaskReport, UndoTodoTaskActions, LoadBusinessmapTasksAsync,
            _settings.Businessmap.Enabled, _settings, _settingsStore);
        _todoTaskPanel.ShowOpenTasks();
        _todoTaskPanel.Show();
        _todoTaskPanel.Activate();
        Dispatcher.BeginInvoke(new Action(_todoTaskPanel.FocusFirstAction));
    }

    private async void ShowTodoTaskHistory(TodoTask task, string? ownerPeerId = null)
    {
        try
        {
            IReadOnlyList<ConversionHistoryEntry> entries;
            IReadOnlyList<ConversionHistoryEntry>? seriesEntries = null;
            IReadOnlyList<TodoTaskEntry>? occurrences = null;
            if (ownerPeerId is null)
            {
                entries = _historyStore?.GetTaskHistory(task.Id, task.Title, TodoTaskDisplay.Reference(task)) ?? [];
                if (task.IsRecurring || !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId))
                {
                    var localOccurrences = _todoTasks.Select(ToTodoTaskEntry)
                        .Where(candidate => candidate.Id == task.Id || !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId) &&
                            string.Equals(candidate.RecurrenceSeriesId, task.RecurrenceSeriesId, StringComparison.Ordinal))
                        .OrderBy(candidate => candidate.CreatedAt).ToArray();
                    occurrences = localOccurrences;
                    seriesEntries = _historyStore?.GetTaskHistoryForTasks(localOccurrences.Select(candidate => candidate.Id)) ?? [];
                }
            }
            else
            {
                var peer = _settings.DesktopPeers.FirstOrDefault(candidate => candidate.Id == ownerPeerId);
                if (peer is null) return;
                var client = _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
                entries = await client.GetTaskHistoryForTaskAsync(peer, task.Id);
                if (task.IsRecurring || !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId))
                {
                    var historyTask = client.GetTaskHistoryForTaskAsync(peer, task.Id, includeRecurrence: true);
                    var tasksTask = client.GetTasksAsync(peer, "all");
                    await Task.WhenAll(historyTask, tasksTask);
                    seriesEntries = await historyTask;
                    var allRemoteTasks = await tasksTask;
                    occurrences = allRemoteTasks.Where(candidate => candidate.Id == task.Id ||
                            !string.IsNullOrWhiteSpace(task.RecurrenceSeriesId) &&
                            string.Equals(candidate.RecurrenceSeriesId, task.RecurrenceSeriesId, StringComparison.Ordinal))
                        .OrderBy(candidate => candidate.CreatedAt).ToArray();
                }
            }

            ShowTodoTaskDialog(new TodoTaskHistoryWindow($"{TodoTaskDisplay.Reference(task)} {task.Title}", entries, seriesEntries, occurrences));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or CryptographicException or InvalidOperationException)
        {
            MessageBox.Show($"Não foi possível carregar o histórico da tarefa:\n{exception.Message}", "Histórico da tarefa", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task<IReadOnlyList<BusinessmapTaskCard>> LoadBusinessmapTasksAsync()
    {
        var configuration = _settings.Businessmap;
        if (!configuration.Enabled) throw new InvalidOperationException("Ative a sincronização nas configurações de tarefas.");
        if (configuration.Boards.Count == 0) throw new InvalidOperationException("Selecione ao menos um quadro nas configurações de tarefas.");
        var key = WorkflowVariableProtection.Unprotect(configuration.ProtectedApiKey);
        using var client = new BusinessmapApiClient(configuration.AccountUrl, key);
        var result = new List<BusinessmapTaskCard>();
        foreach (var boardSettings in configuration.Boards)
        {
            var lanesTask = client.GetLanesAsync(boardSettings.BoardId);
            var cardsTask = client.GetCardsAsync(boardSettings.BoardId);
            var columnsTask = client.GetColumnsAsync(boardSettings.BoardId);
            var ownersTask = client.GetBoardOwnersAsync(boardSettings.BoardId);
            await Task.WhenAll(lanesTask, cardsTask, columnsTask);
            var laneNames = lanesTask.Result.ToDictionary(lane => lane.Id, lane => lane.Name, StringComparer.Ordinal);
            var columnNames = columnsTask.Result.ToDictionary(column => column.Id, column => column.Name, StringComparer.Ordinal);
            IReadOnlyDictionary<string, string> ownerNames;
            try
            {
                ownerNames = (await ownersTask).ToDictionary(owner => owner.Id, owner => owner.Name, StringComparer.Ordinal);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException or ArgumentException or JsonException)
            {
                ownerNames = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            foreach (var card in cardsTask.Result)
            {
                if (boardSettings.UseLaneFilter && !boardSettings.IncludedLaneIds.Contains(card.LaneId, StringComparer.Ordinal)) continue;
                if (boardSettings.HiddenLaneIds.Contains(card.LaneId, StringComparer.Ordinal)) continue;
                if (boardSettings.UseOwnerFilter && !boardSettings.OwnerIds.Contains(card.OwnerId, StringComparer.Ordinal)) continue;
                result.Add(card with
                {
                    BoardName = string.IsNullOrWhiteSpace(card.BoardName) ? boardSettings.BoardName : card.BoardName,
                    LaneName = string.IsNullOrWhiteSpace(card.LaneName) && laneNames.TryGetValue(card.LaneId, out var laneName) ? laneName : card.LaneName,
                    ColumnName = string.IsNullOrWhiteSpace(card.ColumnName) && columnNames.TryGetValue(card.ColumnId, out var columnName) ? columnName : card.ColumnName,
                    OwnerName = string.IsNullOrWhiteSpace(card.OwnerName) && ownerNames.TryGetValue(card.OwnerId, out var ownerName) ? ownerName : card.OwnerName
                });
            }
        }
        return result;
    }

    private void TodoTaskSettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new BusinessmapSettingsWindow(_settings.Businessmap) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        _settings.Businessmap = dialog.Configuration;
        try
        {
            _settingsStore.Save(_settings);
            _todoTaskPanel?.SetBusinessmapEnabled(_settings.Businessmap.Enabled);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Não foi possível salvar as configurações de tarefas: {exception.Message}", "Configurações de tarefas", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowTodoTaskReport()
    {
        var panel = _todoTaskPanel;
        if (panel is null) return;
        if (_todoTaskReportWindow is { IsVisible: true } openReport)
        {
            if (openReport.WindowState == WindowState.Minimized) openReport.WindowState = WindowState.Normal;
            openReport.Activate();
            return;
        }
        panel.SetModalChildActive(true);
        var computers = new List<TodoTaskReportComputer>
        {
            new("__local__", Environment.MachineName, TodoTaskComputerPalette.Local, _historyStore?.Search("Tarefa") ?? [],
                _todoTasks.Select(ToTodoTaskEntry).ToArray())
        };
        var report = _todoTaskReportWindow = new TodoTaskReportWindow(computers) { Owner = panel };
        report.Closed += (_, _) =>
        {
            _todoTaskReportWindow = null;
            panel.SetModalChildActive(false);
        };
        report.Show();
        _ = LoadRemoteTodoTaskReportAsync(report, computers);
    }

    private async Task LoadRemoteTodoTaskReportAsync(TodoTaskReportWindow report, List<TodoTaskReportComputer> computers)
    {
        try
        {
            var peers = await GetConnectedDesktopPeersAsync();
            _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
            var histories = await Task.WhenAll(peers.Select(async peer =>
            {
                try
                {
                    var events = await _desktopTaskApiClient.GetTaskHistoryAsync(peer);
                    IReadOnlyList<TodoTaskEntry> tasks = [];
                    try { tasks = await _desktopTaskApiClient.GetTasksAsync(peer, "all"); }
                    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or CryptographicException or SocketException or NetworkInformationException or InvalidOperationException) { }
                    return (Peer: peer, Events: (IReadOnlyList<ConversionHistoryEntry>?)events, Tasks: tasks, Error: (string?)null);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or CryptographicException or SocketException or NetworkInformationException or InvalidOperationException)
                { return (Peer: peer, Events: (IReadOnlyList<ConversionHistoryEntry>?)null, Tasks: (IReadOnlyList<TodoTaskEntry>)[], Error: exception.Message); }
            }));
            foreach (var (peer, events, tasks, _) in histories.Where(result => result.Events is not null))
            {
                var peerIndex = Math.Max(0, _settings.DesktopPeers.FindIndex(candidate => candidate.Id == peer.Id));
                computers.Add(new TodoTaskReportComputer(peer.Id, peer.Name, TodoTaskComputerPalette.Remote(peerIndex), events!, tasks));
            }
            if (report.IsVisible) report.UpdateComputers(computers);
            var unavailable = histories.Where(result => result.Events is null).Select(result => result.Peer.Name).ToArray();
            if (unavailable.Length > 0 && report.IsVisible)
                MessageBox.Show($"Não foi possível carregar o histórico de: {string.Join(", ", unavailable)}. O relatório continuará com os demais computadores.",
                    "Histórico remoto indisponível", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or CryptographicException or SocketException or NetworkInformationException or InvalidOperationException)
        { }
    }

    private async void EditTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        var availablePeers = _settings.DesktopPeers.ToArray();
        var dialog = new TodoTaskEditWindow(task, connectedPeers: availablePeers, selectedPeerId: ownerPeerId,
            suggestedTags: _todoTaskStore.GetSuggestedTags(), hideTagSuggestion: _todoTaskStore.HideTagSuggestion,
            availableTasks: _todoTaskPanel?.GetTasksForLink(ownerPeerId) ?? _todoTasks.ToArray());
        if (!ShowTodoTaskDialog(dialog)) return;
        if (ownerPeerId is not null)
        {
            var owner = availablePeers.FirstOrDefault(candidate => candidate.Id == ownerPeerId);
            if (owner is null) return;
            try
            {
                if (dialog.TargetPeerId is { } remoteTargetId && remoteTargetId != ownerPeerId)
                {
                    var target = availablePeers.FirstOrDefault(candidate => candidate.Id == remoteTargetId);
                    if (target is null) return;
                    var imported = await ImportRemoteTodoTaskAsync(target, ToTodoTaskEntry(task) with { Title = dialog.TaskTitle,
                        Description = dialog.Description, ReminderIntervalMinutes = dialog.ReminderIntervalMinutes,
                        CategoryColor = dialog.CategoryColor, Urls = dialog.Urls, Checklist = dialog.Checklist.ToList(), Tags = dialog.Tags.ToList(),
                        ScheduledReminderAt = dialog.ScheduledReminderAt, IsCriticalReminder = dialog.IsCriticalReminder,
                        ScheduledReminderSentAt = task.ScheduledReminderAt == dialog.ScheduledReminderAt ? task.ScheduledReminderSentAt : null,
                        LinkedTaskIds = dialog.LinkedTaskIds.ToList(), IsRecurring = dialog.IsRecurring,
                        RecurrenceInterval = dialog.RecurrenceInterval, RecurrenceUnit = dialog.RecurrenceUnit,
                        RecurrenceWeekdays = dialog.RecurrenceWeekdays.ToList(), RecurrenceEndDate = dialog.RecurrenceEndDate,
                        RecurringReminderTime = dialog.RecurringReminderTime, RecurringReminderWeekdays = dialog.RecurringReminderWeekdays.ToList() }, task.Attachments);
                    await (_desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore)).DeleteRemoteTaskAsync(owner, task.Id);
                }
                else
                {
                    var input = new TodoTaskApiTaskInput(dialog.TaskTitle, dialog.Description, dialog.ReminderIntervalMinutes,
                        dialog.CategoryColor, dialog.Urls, task.Attachments, dialog.Checklist, task.CreatedAt, task.CompletedAt,
                        task.LastReminderAt, task.PausedAt, task.PauseReason, task.PausedBy, Tags: dialog.Tags,
                        ScheduledReminderAt: dialog.ScheduledReminderAt, IsCriticalReminder: dialog.IsCriticalReminder,
                        ScheduledReminderSpecified: true, LinkedTaskIds: dialog.LinkedTaskIds,
                        IsRecurring: dialog.IsRecurring, RecurrenceInterval: dialog.RecurrenceInterval, RecurrenceUnit: dialog.RecurrenceUnit,
                        RecurrenceWeekdays: dialog.RecurrenceWeekdays, RecurrenceEndDate: dialog.RecurrenceEndDate,
                        RecurringReminderTime: dialog.RecurringReminderTime, RecurringReminderWeekdays: dialog.RecurringReminderWeekdays);
                    await UpdateRemoteTodoTaskWithReciprocalLinksAsync(owner, task, input,
                        _todoTaskPanel?.GetTasksForLink(ownerPeerId) ?? []);
                }
                _todoTaskPanel?.RefreshRemoteTasksAsync();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or CryptographicException)
            { MessageBox.Show($"Não foi possível atualizar a tarefa em {owner.Name}:\n{exception.Message}", "Tarefa remota", MessageBoxButton.OK, MessageBoxImage.Warning); }
            return;
        }
        if (dialog.TargetPeerId is { } targetPeerId)
        {
            var peer = availablePeers.FirstOrDefault(candidate => candidate.Id == targetPeerId);
            if (peer is null) return;
            try
            {
                await ImportRemoteTodoTaskAsync(peer, ToTodoTaskEntry(task) with
                {
                    Title = dialog.TaskTitle,
                    Description = dialog.Description,
                    ReminderIntervalMinutes = dialog.ReminderIntervalMinutes,
                    CategoryColor = dialog.CategoryColor,
                    Urls = dialog.Urls,
                    Attachments = string.Empty,
                    LastReminderAt = task.ReminderIntervalMinutes != dialog.ReminderIntervalMinutes
                        ? dialog.ReminderIntervalMinutes is null ? null : DateTimeOffset.Now
                        : task.LastReminderAt,
                    Checklist = dialog.Checklist.ToList(),
                    Tags = dialog.Tags.ToList(),
                    ScheduledReminderAt = dialog.ScheduledReminderAt,
                    IsCriticalReminder = dialog.IsCriticalReminder,
                    ScheduledReminderSentAt = task.ScheduledReminderAt == dialog.ScheduledReminderAt ? task.ScheduledReminderSentAt : null,
                    LinkedTaskIds = dialog.LinkedTaskIds.ToList(), IsRecurring = dialog.IsRecurring,
                    RecurrenceInterval = dialog.RecurrenceInterval, RecurrenceUnit = dialog.RecurrenceUnit,
                    RecurrenceWeekdays = dialog.RecurrenceWeekdays.ToList(), RecurrenceEndDate = dialog.RecurrenceEndDate,
                    RecurringReminderTime = dialog.RecurringReminderTime, RecurringReminderWeekdays = dialog.RecurringReminderWeekdays.ToList()
                }, task.Attachments);
                CloseCriticalTaskReminder(task.Id);
                _todoTasks.Remove(task);
                SaveTodoTasks();
                RecordTodoTaskChange("movida", task, $"Tarefa movida para {peer.Name}: {TodoTaskDisplay.Reference(task)} {task.Title}");
                _todoTaskPanel?.Refresh();
                _todoTaskPanel?.RefreshRemoteTasksAsync();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or CryptographicException)
            {
                MessageBox.Show($"A tarefa permaneceu neste computador. Não foi possível concluir a cópia em {peer.Name}:\n{exception.Message}",
                    "Não foi possível mover a tarefa", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }
        var previousTask = FromTodoTaskEntry(ToTodoTaskEntry(task));
        var attachmentErrors = OrganizeTodoTaskAttachments(task, dialog.Attachments);
        var newChecklist = dialog.Checklist.ToList();
        var checklistChanged = !task.Checklist.SequenceEqual(newChecklist);
        var tagsChanged = !task.Tags.SequenceEqual(dialog.Tags, StringComparer.OrdinalIgnoreCase);
        var linkedTasksChanged = !task.LinkedTaskIds.SequenceEqual(dialog.LinkedTaskIds, StringComparer.Ordinal);
        var recurrenceChanged = task.IsRecurring != dialog.IsRecurring || task.RecurrenceInterval != dialog.RecurrenceInterval ||
            task.RecurrenceUnit != dialog.RecurrenceUnit || !task.RecurrenceWeekdays.SequenceEqual(dialog.RecurrenceWeekdays) || task.RecurrenceEndDate?.Date != dialog.RecurrenceEndDate?.Date;
        var changed = task.Title != dialog.TaskTitle || task.Description != dialog.Description || task.Urls != dialog.Urls || task.Attachments != dialog.Attachments || checklistChanged || tagsChanged || linkedTasksChanged || recurrenceChanged;
        var reminderChanged = task.ReminderIntervalMinutes != dialog.ReminderIntervalMinutes;
        var scheduledReminderChanged = task.ScheduledReminderAt != dialog.ScheduledReminderAt;
        var recurringReminderChanged = task.RecurringReminderTime != dialog.RecurringReminderTime || !task.RecurringReminderWeekdays.SequenceEqual(dialog.RecurringReminderWeekdays);
        changed |= reminderChanged || scheduledReminderChanged || recurringReminderChanged || task.IsCriticalReminder != dialog.IsCriticalReminder || task.CategoryColor != dialog.CategoryColor;
        task.Title = dialog.TaskTitle;
        task.Description = dialog.Description;
        task.ReminderIntervalMinutes = dialog.ReminderIntervalMinutes;
        task.ScheduledReminderAt = dialog.ScheduledReminderAt;
        task.IsCriticalReminder = dialog.IsCriticalReminder;
        task.RecurringReminderTime = dialog.RecurringReminderTime;
        task.RecurringReminderWeekdays = dialog.RecurringReminderWeekdays.ToList();
        if (recurringReminderChanged) task.ScheduledReminderSentAt = null;
        if (scheduledReminderChanged)
        {
            task.ScheduledReminderSentAt = null;
            CloseCriticalTaskReminder(task.Id);
        }
        task.CategoryColor = dialog.CategoryColor;
        ApplyRecurrence(task, dialog);
        task.Urls = dialog.Urls;
        task.Checklist = newChecklist;
        task.Tags = dialog.Tags.ToList();
        UpdateTodoTaskLinks(task, dialog.LinkedTaskIds);
        ApplyEditedRecurringTaskToPendingOccurrences(task);
        if (reminderChanged) task.LastReminderAt = task.ReminderIntervalMinutes is null ? null : DateTimeOffset.Now;
        SaveTodoTasks();
        if (changed) RecordTodoTaskChange("editada", task, DescribeTodoTaskChanges(previousTask, task));
        _todoTaskPanel?.Refresh();
        ShowTodoTaskAttachmentErrors(attachmentErrors);
    }

    private async void DuplicateTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        var now = DateTimeOffset.Now;
        var duplicateEntry = TodoTaskDuplicatePolicy.CreateDuplicate(ToTodoTaskEntry(task), Guid.NewGuid().ToString("N"), now);
        var draft = FromTodoTaskEntry(duplicateEntry);
        var availablePeers = _settings.DesktopPeers.ToArray();
        var dialog = new TodoTaskEditWindow(draft, connectedPeers: availablePeers, selectedPeerId: ownerPeerId,
            suggestedTags: _todoTaskStore.GetSuggestedTags(), hideTagSuggestion: _todoTaskStore.HideTagSuggestion,
            availableTasks: _todoTaskPanel?.GetTasksForLink(ownerPeerId) ?? _todoTasks.ToArray());
        if (!ShowTodoTaskDialog(dialog)) return;

        if (dialog.TargetPeerId is { } targetPeerId)
        {
            var owner = availablePeers.FirstOrDefault(peer => peer.Id == targetPeerId);
            if (owner is null) return;
            var input = new TodoTaskApiTaskInput(dialog.TaskTitle, dialog.Description, dialog.ReminderIntervalMinutes,
                dialog.CategoryColor, dialog.Urls, string.Empty, dialog.Checklist, now,
                Tags: dialog.Tags, ScheduledReminderAt: dialog.ScheduledReminderAt,
                IsCriticalReminder: dialog.IsCriticalReminder, ScheduledReminderSpecified: true,
                LinkedTaskIds: dialog.LinkedTaskIds, IsRecurring: dialog.IsRecurring,
                RecurrenceInterval: dialog.RecurrenceInterval, RecurrenceUnit: dialog.RecurrenceUnit,
                RecurrenceWeekdays: dialog.RecurrenceWeekdays, RecurrenceEndDate: dialog.RecurrenceEndDate,
                RecurringReminderTime: dialog.RecurringReminderTime,
                RecurringReminderWeekdays: dialog.RecurringReminderWeekdays);
            try
            {
                await CreateRemoteTodoTaskAsync(owner, input, dialog.Attachments);
                _todoTaskPanel?.RefreshRemoteTasksAsync();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or CryptographicException)
            {
                MessageBox.Show($"Não foi possível duplicar a tarefa em {owner.Name}:\n{exception.Message}",
                    "Tarefa remota", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }

        var duplicateTask = FromTodoTaskEntry(_todoTaskStore.Create(dialog.TaskTitle, dialog.Description, now,
            dialog.ReminderIntervalMinutes, dialog.CategoryColor, dialog.Urls, dialog.Attachments));
        duplicateTask.Checklist = dialog.Checklist.ToList();
        duplicateTask.Tags = dialog.Tags.ToList();
        duplicateTask.ScheduledReminderAt = dialog.ScheduledReminderAt;
        duplicateTask.IsCriticalReminder = dialog.IsCriticalReminder;
        duplicateTask.RecurringReminderTime = dialog.RecurringReminderTime;
        duplicateTask.RecurringReminderWeekdays = dialog.RecurringReminderWeekdays.ToList();
        ApplyRecurrence(duplicateTask, dialog);
        UpdateTodoTaskLinks(duplicateTask, dialog.LinkedTaskIds);
        var attachmentErrors = OrganizeTodoTaskAttachments(duplicateTask, dialog.Attachments);
        _todoTasks.Add(duplicateTask);
        SaveTodoTasks();
        RecordTodoTaskChange("duplicada", duplicateTask,
            $"Tarefa duplicada: {TodoTaskDisplay.Reference(duplicateTask)} {duplicateTask.Title}");
        _todoTaskPanel?.Refresh();
        ShowTodoTaskAttachmentErrors(attachmentErrors);
    }

    private async Task<IReadOnlyList<DesktopPairedPeer>> GetConnectedDesktopPeersAsync()
    {
        if (_settings.DesktopPeers.Count == 0) return [];
        _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
        var checks = await Task.WhenAll(_settings.DesktopPeers.Select(async peer =>
        {
            try { await _desktopTaskApiClient.GetTasksAsync(peer, "open"); return peer; }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or CryptographicException or SocketException or NetworkInformationException or InvalidOperationException)
            { return null; }
        }));
        return checks.Where(peer => peer is not null).Cast<DesktopPairedPeer>().ToArray();
    }

    private async Task<TodoTaskEntry> CreateRemoteTodoTaskAsync(DesktopPairedPeer peer, TodoTaskApiTaskInput task, string attachmentPaths)
    {
        _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
        var created = await _desktopTaskApiClient.CreateTaskAsync(peer, task);
        var attachments = attachmentPaths.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            if (attachments.Length > 0) await _desktopTaskApiClient.UploadAttachmentsAsync(peer, created.Id, attachments);
        }
        catch
        {
            try { await _desktopTaskApiClient.DeleteTaskAsync(peer, created.Id); }
            catch { }
            throw;
        }
        return created;
    }

    private async Task<TodoTaskEntry> ImportRemoteTodoTaskAsync(DesktopPairedPeer peer, TodoTaskEntry task, string attachmentPaths)
    {
        _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
        var imported = await _desktopTaskApiClient.ImportTaskAsync(peer, task);
        var attachments = attachmentPaths.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (attachments.Length > 0)
            await _desktopTaskApiClient.UploadAttachmentsAsync(peer, imported.Id, attachments,
                imported.Attachments.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return imported;
    }

    private async Task UpdateRemoteTodoTaskWithReciprocalLinksAsync(DesktopPairedPeer peer, TodoTask task,
        TodoTaskApiTaskInput input, IReadOnlyList<TodoTask> candidates)
    {
        var nextIds = (input.LinkedTaskIds ?? []).Where(id => id != task.Id).Distinct(StringComparer.Ordinal).ToArray();
        var previousIds = task.LinkedTaskIds.ToHashSet(StringComparer.Ordinal);
        var nextSet = nextIds.ToHashSet(StringComparer.Ordinal);
        var changedTargets = new List<(TodoTask Task, List<string> PreviousIds)>();
        var client = _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
        try
        {
            foreach (var linked in candidates.Where(candidate => candidate.Id != task.Id &&
                         (previousIds.Contains(candidate.Id) || nextSet.Contains(candidate.Id))))
            {
                var oldIds = linked.LinkedTaskIds.ToList();
                var updatedIds = oldIds.ToList();
                if (nextSet.Contains(linked.Id))
                {
                    if (!updatedIds.Contains(task.Id, StringComparer.Ordinal)) updatedIds.Add(task.Id);
                }
                else updatedIds.RemoveAll(id => id == task.Id);
                if (oldIds.SequenceEqual(updatedIds, StringComparer.Ordinal)) continue;
                var updated = await client.UpdateTaskAsync(peer, ToTodoTaskApiInput(linked, updatedIds), linked.Id);
                if (updated is null) throw new InvalidOperationException($"A tarefa vinculada {TodoTaskDisplay.Reference(linked)} não foi encontrada no computador {peer.Name}.");
                changedTargets.Add((linked, oldIds));
                linked.LinkedTaskIds = updatedIds;
            }

            var result = await client.UpdateTaskAsync(peer, input, task.Id);
            if (result is null) throw new InvalidOperationException("A tarefa não foi encontrada no computador remoto.");
            task.LinkedTaskIds = nextIds.ToList();
        }
        catch
        {
            foreach (var changed in changedTargets.AsEnumerable().Reverse())
            {
                try { await client.UpdateTaskAsync(peer, ToTodoTaskApiInput(changed.Task, changed.PreviousIds), changed.Task.Id); }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or CryptographicException) { }
                changed.Task.LinkedTaskIds = changed.PreviousIds;
            }
            throw;
        }
    }

    private static TodoTaskApiTaskInput ToTodoTaskApiInput(TodoTask task, IReadOnlyList<string>? linkedTaskIds = null)
        => new(task.Title, task.Description, task.ReminderIntervalMinutes, task.CategoryColor, task.Urls, task.Attachments,
            task.Checklist, task.CreatedAt, task.CompletedAt, task.LastReminderAt, task.PausedAt, task.PauseReason, task.PausedBy,
            task.Tags, task.SolutionDescription, task.ScheduledReminderAt, task.IsCriticalReminder, task.ScheduledReminderSentAt,
            ScheduledReminderSpecified: true, LinkedTaskIds: linkedTaskIds ?? task.LinkedTaskIds,
            IsRecurring: task.IsRecurring, RecurrenceInterval: task.RecurrenceInterval, RecurrenceUnit: task.RecurrenceUnit,
            RecurrenceWeekdays: task.RecurrenceWeekdays, RecurrenceEndDate: task.RecurrenceEndDate,
            RecurringReminderTime: task.RecurringReminderTime, RecurringReminderWeekdays: task.RecurringReminderWeekdays);

    private void _discoveryStatusForTaskTransfer(string computerName, string taskTitle)
    {
        Notify("Tarefa criada no outro JMD", $"{taskTitle} · {computerName}", false);
    }

    public void ShowTodoTaskFromNotification(string taskId)
    {
        var task = _todoTasks.FirstOrDefault(candidate => candidate.Id == taskId);
        if (task is not null) EditTodoTask(task);
    }

    private async void ToggleTodoTaskChecklist(TodoTask task, int index, string? ownerPeerId = null)
    {
        if (index < 0 || index >= task.Checklist.Count) return;
        var proposedChecklist = task.Checklist.Select((entry, entryIndex) => entryIndex == index
            ? entry with { IsCompleted = !entry.IsCompleted } : entry).ToList();
        var willComplete = task.CompletedAt is null && TodoTaskChecklistWeightPolicy.IsComplete(proposedChecklist);
        string? solutionDescription = null;
        if (willComplete && _settings.AllowTodoTaskSolutionDescription)
        {
            var solutionDialog = new TodoTaskSolutionWindow($"{TodoTaskDisplay.Reference(task)} {task.Title}");
            if (!ShowTodoTaskDialog(solutionDialog)) return;
            solutionDescription = solutionDialog.SolutionDescription;
        }
        if (ownerPeerId is not null)
        {
            await UpdateRemoteTaskAsync(ownerPeerId, task, async (peer, api) => await api.SetChecklistStepAsync(peer, task.Id, index, !task.Checklist[index].IsCompleted, solutionDescription));
            if (!task.Checklist[index].IsCompleted) ActivationSoundService.PlayTaskStepCompleted(_settings.TodoTaskStepCompletedSound);
            return;
        }
        task.Checklist[index] = task.Checklist[index] with { IsCompleted = !task.Checklist[index].IsCompleted };
        var completedPercent = TodoTaskChecklistWeightPolicy.CompletedPercent(task.Checklist);
        RecordTodoTaskChange("checklist", task,
            $"Item \"{task.Checklist[index].Title}\" {(task.Checklist[index].IsCompleted ? "concluído" : "reaberto")} na tarefa {TodoTaskDisplay.Reference(task)} {task.Title} — {completedPercent:0.#}% concluído");
        if (task.CompletedAt is null && TodoTaskChecklistWeightPolicy.IsComplete(task.Checklist))
        {
            CompleteTodoTask(task, solutionDescription: solutionDescription);
            return;
        }
        if (task.Checklist[index].IsCompleted)
            ActivationSoundService.PlayTaskStepCompleted(_settings.TodoTaskStepCompletedSound);
        SaveTodoTasks();
        _todoTaskPanel?.Refresh();
    }

    private void CompleteTodoTaskWithSolution(TodoTask task, string? ownerPeerId = null)
    {
        var dialog = new TodoTaskSolutionWindow($"{TodoTaskDisplay.Reference(task)} {task.Title}");
        if (!ShowTodoTaskDialog(dialog)) return;
        CompleteTodoTask(task, ownerPeerId, dialog.SolutionDescription);
    }

    private async void SkipRecurringTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        if (!task.IsRecurring || task.CompletedAt is not null) return;
        if (ownerPeerId is not null)
        {
            await UpdateRemoteTaskAsync(ownerPeerId, task, (peer, api) => api.SetTaskStateAsync(peer, task.Id, "skip"));
            return;
        }
        var now = DateTimeOffset.Now;
        task.CompletedAt = now;
        task.SkippedAt = now;
        task.SolutionDescription = string.Empty;
        CloseCriticalTaskReminder(task.Id);
        SaveTodoTasks();
        RecordTodoTaskChange("pulada", task, $"Ocorrência recorrente pulada: {TodoTaskDisplay.Reference(task)} {task.Title}");
        CreateNextRecurringOccurrence(task);
        _todoTaskPanel?.Refresh();
    }

    private async void CompleteTodoTask(TodoTask task, string? ownerPeerId = null, string? solutionDescription = null)
    {
        if (ownerPeerId is not null) { await UpdateRemoteTaskAsync(ownerPeerId, task, (peer, api) => api.SetTaskStateAsync(peer, task.Id, "complete", new TodoTaskApiTaskCompletion(solutionDescription))); return; }
        if (task.CompletedAt is not null) return;
        if (task.PausedAt is not null) UnpauseTodoTask(task);
        task.CompletedAt = DateTimeOffset.Now;
        task.SolutionDescription = solutionDescription ?? string.Empty;
        CloseCriticalTaskReminder(task.Id);
        ActivationSoundService.PlayTodoTaskCompleted(_settings.TodoTaskCompletedSound);
        SaveTodoTasks();
        RecordTodoTaskChange("concluída", task, $"Tarefa concluída: {TodoTaskDisplay.Reference(task)} {task.Title}" +
            (string.IsNullOrWhiteSpace(task.SolutionDescription) ? string.Empty : $" · Solução: {task.SolutionDescription}"));
        CreateNextRecurringOccurrence(task);
        _todoTaskPanel?.Refresh();
    }

    private async void ReopenTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        if (ownerPeerId is not null) { await UpdateRemoteTaskAsync(ownerPeerId, task, (peer, api) => api.SetTaskStateAsync(peer, task.Id, "reopen")); return; }
        if (task.CompletedAt is null) return;
        task.CompletedAt = null;
        task.SkippedAt = null;
        SaveTodoTasks();
        RecordTodoTaskChange("reaberta", task, $"Tarefa reaberta: {TodoTaskDisplay.Reference(task)} {task.Title}");
        _todoTaskPanel?.Refresh();
    }

    private async void PauseTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        if (task.CompletedAt is not null || task.PausedAt is not null) return;
        var dialog = new TodoTaskPauseWindow($"{TodoTaskDisplay.Reference(task)} {task.Title}");
        if (!ShowTodoTaskDialog(dialog)) return;
        if (ownerPeerId is not null) { await UpdateRemoteTaskAsync(ownerPeerId, task, (peer, api) => api.SetTaskStateAsync(peer, task.Id, "pause", new TodoTaskApiPauseInput(dialog.Reason, dialog.Responsible))); return; }

        task.PausedAt = DateTimeOffset.Now;
        task.PauseReason = dialog.Reason;
        task.PausedBy = dialog.Responsible;
        CloseCriticalTaskReminder(task.Id);
        SaveTodoTasks();
        var pauseDetails = string.Join(" - ", new[]
        {
            string.IsNullOrWhiteSpace(task.PausedBy) ? null : $"Responsável: {task.PausedBy}",
            string.IsNullOrWhiteSpace(task.PauseReason) ? null : $"Motivo: {task.PauseReason}"
        }.Where(detail => detail is not null));
        RecordTodoTaskChange("pausada", task, $"Tarefa pausada: {TodoTaskDisplay.Reference(task)} {task.Title}" + (pauseDetails.Length == 0 ? "" : $" - {pauseDetails}"));
        _todoTaskPanel?.Refresh();
    }

    private async void UnpauseTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        if (ownerPeerId is not null) { await UpdateRemoteTaskAsync(ownerPeerId, task, (peer, api) => api.SetTaskStateAsync(peer, task.Id, "unpause")); return; }
        if (task.PausedAt is null) return;
        var pausedBy = task.PausedBy;
        task.PausedAt = null;
        task.PauseReason = string.Empty;
        task.PausedBy = string.Empty;
        task.LastReminderAt = DateTimeOffset.Now;
        SaveTodoTasks();
        RecordTodoTaskChange("destravada", task, $"Tarefa destravada por {pausedBy}: {TodoTaskDisplay.Reference(task)} {task.Title}");
        _todoTaskPanel?.Refresh();
    }

    private bool ShowTodoTaskDialog(Window dialog)
    {
        var panel = _todoTaskPanel;
        var hasVisiblePanel = panel is { IsVisible: true };
        if (hasVisiblePanel)
        {
            panel!.SetModalChildActive(true);
            dialog.Owner = panel;
        }
        else if (IsVisible)
        {
            dialog.Owner = this;
        }

        var wasShowingDialog = _showingDialog;
        var previousTaskEditor = _activeTodoTaskEditWindow;
        if (dialog is TodoTaskEditWindow taskEditor) _activeTodoTaskEditWindow = taskEditor;
        _showingDialog = true;
        try
        {
            return dialog.ShowDialog() == true;
        }
        finally
        {
            _activeTodoTaskEditWindow = previousTaskEditor;
            _showingDialog = wasShowingDialog;
            if (hasVisiblePanel) panel!.SetModalChildActive(false);
        }
    }

    private async void DeleteTodoTask(TodoTask task, string? ownerPeerId = null)
    {
        if (ownerPeerId is not null)
        {
            var peer = _settings.DesktopPeers.FirstOrDefault(candidate => candidate.Id == ownerPeerId);
            if (peer is null) return;
            try { await (_desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore)).DeleteRemoteTaskAsync(peer, task.Id); _todoTaskPanel?.RefreshRemoteTasksAsync(); }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or CryptographicException or InvalidOperationException) { MessageBox.Show(exception.Message, "Tarefa remota", MessageBoxButton.OK, MessageBoxImage.Warning); }
            return;
        }
        _todoTasks.Remove(task);
        foreach (var linked in _todoTasks)
            linked.LinkedTaskIds.RemoveAll(id => string.Equals(id, task.Id, StringComparison.Ordinal));
        CloseCriticalTaskReminder(task.Id);
        SaveTodoTasks();
        RecordTodoTaskChange("excluída", task, $"Tarefa excluída: {TodoTaskDisplay.Reference(task)} {task.Title}");
        _todoTaskPanel?.Refresh();
    }

    private async Task UpdateRemoteTaskAsync(string peerId, TodoTask task, Func<DesktopPairedPeer, DesktopTaskApiClient, Task<TodoTaskEntry>> operation)
    {
        var peer = _settings.DesktopPeers.FirstOrDefault(candidate => candidate.Id == peerId);
        if (peer is null) return;
        try { await operation(peer, _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore)); _todoTaskPanel?.RefreshRemoteTasksAsync(); }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or CryptographicException or InvalidOperationException)
        { MessageBox.Show($"Não foi possível atualizar a tarefa em {peer.Name}:\n{exception.Message}", "Tarefa remota", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void UndoTodoTaskActions(IReadOnlyList<TodoTaskEntry> previousTasks)
    {
        _todoTasks.Clear();
        foreach (var task in previousTasks)
            _todoTasks.Add(FromTodoTaskEntry(task with { Checklist = task.Checklist is null ? [] : [.. task.Checklist] }));
        SaveTodoTasks();
        RecordActionHistory("Tarefa ação desfeita", string.Empty, "A última ação no painel de tarefas foi desfeita.");
        _todoTaskPanel?.Refresh();
    }

    private void RecordTodoTaskChange(string change, TodoTask task, string summary)
        => RecordActionHistory($"Tarefa {change} — {TodoTaskDisplay.Reference(task)} {task.Title}", string.Empty, summary, taskId: task.Id);

    private static string DescribeTodoTaskChanges(TodoTask before, TodoTask after)
    {
        var changes = new List<string>();
        var taskLabel = $"na tarefa {TodoTaskDisplay.Reference(after)} {after.Title}";
        if (before.Title != after.Title) changes.Add($"Título alterado para: {after.Title}");
        if (before.Description != after.Description) changes.Add("Descrição alterada");
        if (before.CategoryColor != after.CategoryColor) changes.Add($"Prioridade alterada para {after.CategoryColor}");
        if (before.ReminderIntervalMinutes != after.ReminderIntervalMinutes)
            changes.Add(after.ReminderIntervalMinutes is { } interval ? $"Lembrete alterado para cada {interval} minutos" : "Lembrete desativado");
        if (before.ScheduledReminderAt != after.ScheduledReminderAt)
            changes.Add(after.ScheduledReminderAt is { } scheduled ? $"Lembrete agendado para {scheduled.LocalDateTime:g}" : "Lembrete agendado removido");
        if (before.IsCriticalReminder != after.IsCriticalReminder)
            changes.Add(after.IsCriticalReminder ? "Notificação máxima ativada" : "Notificação máxima desativada");
        if (before.IsRecurring != after.IsRecurring || before.RecurrenceInterval != after.RecurrenceInterval || before.RecurrenceUnit != after.RecurrenceUnit ||
            !before.RecurrenceWeekdays.SequenceEqual(after.RecurrenceWeekdays) || before.RecurrenceEndDate?.Date != after.RecurrenceEndDate?.Date)
            changes.Add(after.IsRecurring
                ? $"Recorrência a cada {after.RecurrenceInterval} {after.RecurrenceUnit}(s)" + (after.RecurrenceEndDate is { } end ? $", até {end:dd/MM/yyyy}" : string.Empty)
                : "Recorrência desativada");
        if (!before.LinkedTaskIds.SequenceEqual(after.LinkedTaskIds, StringComparer.Ordinal))
            changes.Add("Vínculos entre tarefas atualizados");
        changes.AddRange(DescribeLineChanges(before.Attachments, after.Attachments, "anexo", taskLabel));
        changes.AddRange(DescribeLineChanges(before.Urls, after.Urls, "URL", taskLabel));

        var beforeByTitle = before.Checklist.GroupBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.CurrentCultureIgnoreCase);
        var afterByTitle = after.Checklist.GroupBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.CurrentCultureIgnoreCase);
        changes.AddRange(after.Checklist.Where(item => !beforeByTitle.ContainsKey(item.Title)).Select(item => $"Etapa adicionada: {item.Title}"));
        changes.AddRange(before.Checklist.Where(item => !afterByTitle.ContainsKey(item.Title)).Select(item => $"Etapa removida: {item.Title}"));
        foreach (var item in after.Checklist.Where(item => beforeByTitle.ContainsKey(item.Title)))
        {
            var previous = beforeByTitle[item.Title];
            if (previous.Weight != item.Weight) changes.Add($"Peso da etapa \"{item.Title}\" alterado para {item.Weight:0.#}%");
            if (previous.IsCompleted != item.IsCompleted) changes.Add($"Etapa \"{item.Title}\" {(item.IsCompleted ? "concluída" : "reaberta")}");
        }
        return changes.Count == 0 ? "Nenhuma alteração registrada" : string.Join(Environment.NewLine, changes);
    }

    private static IEnumerable<string> DescribeLineChanges(string before, string after, string itemType, string taskLabel)
    {
        var oldItems = before.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newItems = after.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return newItems.Except(oldItems).Select(item => $"Adicionado {itemType} {item} {taskLabel}")
            .Concat(oldItems.Except(newItems).Select(item => $"Removido {itemType} {item} {taskLabel}"));
    }

    private void SaveTodoTasks() => _todoTaskStore.SaveAll(_todoTasks.Select(ToTodoTaskEntry));

    private IReadOnlyList<string> OrganizeTodoTaskAttachments(TodoTask task, string attachments)
    {
        var folder = _settings.Businessmap.TaskAttachmentsFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            task.Attachments = attachments;
            return [];
        }

        var result = TodoTaskAttachmentOrganizer.Organize(attachments, folder, task.CreatedAt, task.TaskNumber);
        task.Attachments = string.Join(Environment.NewLine, result.Paths);
        return result.Errors;
    }

    private static void ShowTodoTaskAttachmentErrors(IReadOnlyList<string> errors)
    {
        if (errors.Count == 0) return;
        MessageBox.Show("A tarefa foi salva, mas alguns anexos não puderam ser organizados. Os caminhos originais foram mantidos:\n\n" +
            string.Join("\n", errors), "Anexos de tarefas", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void CheckTodoTaskReminders(object? sender, EventArgs e)
    {
        var availabilityCheckTime = DateTimeOffset.Now;
        if (_todoTasks.Any(task => task.CompletedAt is null && task.CreatedAt > availabilityCheckTime.AddSeconds(-15) && task.CreatedAt <= availabilityCheckTime))
            _todoTaskPanel?.Refresh();
        // Task reminders are a notification event: outside the configured window,
        // defer both the popup and its sound until the next timer tick in range.
        if (!IsNotificationTimeAllowed(DateTime.Now)) return;

        var now = DateTimeOffset.Now;
        var scheduledTasks = _todoTasks.Where(task => task.CompletedAt is null && task.PausedAt is null &&
            task.ScheduledReminderAt is { } reminderAt && reminderAt <= now &&
            (task.ScheduledReminderSentAt is null || task.ScheduledReminderSentAt < reminderAt)).ToList();
        foreach (var task in scheduledTasks)
        {
            var message = $"{TodoTaskDisplay.Reference(task)} {task.Title}";
            if (task.IsCriticalReminder)
            {
                var alertSound = _settings.TaskReminderSound == ActivationSoundService.None
                    ? ActivationSoundService.Fanfare : _settings.TaskReminderSound;
                ActivationSoundService.PlayTaskReminder(alertSound);
                ShowCriticalTaskReminder(task);
            }
            else
                Notify("Lembrete agendado", message, true, displayDuration: TimeSpan.FromSeconds(12),
                    clickTarget: NotificationClickTarget.ForTodoTask(task.Id));
            task.ScheduledReminderSentAt = now;
            _todoTaskStore.MarkScheduledReminderSent(task.Id, now);
        }
        var recurringCriticalTasks = _todoTasks.Where(task => task.IsRecurring && task.IsCriticalReminder && task.CompletedAt is null &&
            task.PausedAt is null && TodoTaskRecurrencePolicy.IsReminderDue(now.LocalDateTime,
                task.RecurringReminderTime ?? "09:00", task.RecurringReminderWeekdays, task.ScheduledReminderSentAt)).ToList();
        foreach (var task in recurringCriticalTasks)
        {
            var alertSound = _settings.TaskReminderSound == ActivationSoundService.None
                ? ActivationSoundService.Fanfare : _settings.TaskReminderSound;
            ActivationSoundService.PlayTaskReminder(alertSound);
            ShowCriticalTaskReminder(task);
            task.ScheduledReminderSentAt = now;
            _todoTaskStore.MarkScheduledReminderSent(task.Id, now);
        }
        var dueTasks = _todoTasks.Where(task => task.CompletedAt is null && task.PausedAt is null && task.ReminderIntervalMinutes is { } interval &&
            now - (task.LastReminderAt ?? task.CreatedAt) >= TimeSpan.FromMinutes(interval)).ToList();
        foreach (var task in dueTasks)
        {
            task.LastReminderAt = now;
            _todoTaskStore.MarkReminderSent(task.Id, now);
            if (scheduledTasks.Contains(task)) continue;
            ActivationSoundService.PlayTaskReminder(_settings.TaskReminderSound);
            Notify("Lembrete de tarefa", $"{TodoTaskDisplay.Reference(task)} {task.Title}", true,
                displayDuration: TimeSpan.FromSeconds(12), clickTarget: NotificationClickTarget.ForTodoTask(task.Id));
        }
        if (!_settings.NotifyRemoteTodoTasks || _checkingRemoteTaskReminders || _settings.DesktopPeers.Count == 0 ||
            DateTime.Now - _lastRemoteTaskReminderCheck < TimeSpan.FromMinutes(1)) return;
        _checkingRemoteTaskReminders = true;
        _lastRemoteTaskReminderCheck = DateTime.Now;
        try
        {
            _desktopTaskApiClient ??= new DesktopTaskApiClient(_settings, _settingsStore);
            var peers = _settings.DesktopPeers.ToArray();
            var remoteTasks = await Task.WhenAll(peers.Select(async peer =>
            {
                try { return (Peer: peer, Tasks: await _desktopTaskApiClient.GetTasksAsync(peer, "open")); }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException or CryptographicException or SocketException or NetworkInformationException or InvalidOperationException or InvalidDataException)
                { return (Peer: peer, Tasks: (IReadOnlyList<TodoTaskEntry>)[]); }
            }));
            foreach (var (peer, tasks) in remoteTasks)
            foreach (var task in tasks.Where(task => task.CompletedAt is null && task.PausedAt is null && task.ReminderIntervalMinutes is > 0))
            {
                var baseline = task.LastReminderAt ?? task.CreatedAt;
                if (now - baseline < TimeSpan.FromMinutes(task.ReminderIntervalMinutes!.Value)) continue;
                var key = $"{peer.Id}:{task.Id}:{baseline.UtcTicks}";
                if (!_remoteTaskReminderNotifications.Add(key)) continue;
                ActivationSoundService.PlayTaskReminder(_settings.TaskReminderSound);
                Notify("Lembrete de tarefa de outro JMD", $"{peer.Name} · {TodoTaskDisplay.Reference(FromTodoTaskEntry(task))} {task.Title}", true,
                    displayDuration: TimeSpan.FromSeconds(12));
            }
            if (_remoteTaskReminderNotifications.Count > 5000) _remoteTaskReminderNotifications.Clear();
        }
        finally { _checkingRemoteTaskReminders = false; }
    }

    private static TodoTaskEntry ToTodoTaskEntry(TodoTask task)
        => new(task.Id, task.Title, task.Description, task.CreatedAt, task.CompletedAt, task.TaskNumber,
            task.ReminderIntervalMinutes, task.CategoryColor, task.LastReminderAt, task.Urls, task.Attachments,
            task.PausedAt, task.PauseReason, task.PausedBy, task.Checklist, task.Tags, task.SolutionDescription,
            task.ScheduledReminderAt, task.IsCriticalReminder, task.ScheduledReminderSentAt, task.LinkedTaskIds,
            task.IsRecurring, task.RecurrenceInterval, task.RecurrenceUnit, task.RecurrenceWeekdays, task.RecurrenceEndDate,
            task.RecurringReminderTime, task.RecurringReminderWeekdays, task.RecurrenceSeriesId, task.SkippedAt);

    private void ShowCriticalTaskReminder(TodoTask task)
    {
        if (_criticalTaskReminderWindows.TryGetValue(task.Id, out var existing) && existing.IsVisible) return;
        var window = new CriticalTaskReminderWindow(task, ShowTodoTaskPanel);
        _criticalTaskReminderWindows[task.Id] = window;
        window.Closed += (_, _) => _criticalTaskReminderWindows.Remove(task.Id);
        window.Show();
        window.Activate();
    }

    private void CloseCriticalTaskReminder(string taskId)
    {
        if (_criticalTaskReminderWindows.TryGetValue(taskId, out var window)) window.Close();
    }

    private static TodoTask FromTodoTaskEntry(TodoTaskEntry task)
        => new() { Id = task.Id, Title = task.Title, Description = task.Description, CreatedAt = task.CreatedAt, CompletedAt = task.CompletedAt,
            TaskNumber = task.TaskNumber, ReminderIntervalMinutes = task.ReminderIntervalMinutes, CategoryColor = task.CategoryColor,
            LastReminderAt = task.LastReminderAt, Urls = task.Urls, Attachments = task.Attachments, PausedAt = task.PausedAt,
            PauseReason = task.PauseReason, PausedBy = task.PausedBy, Checklist = task.Checklist ?? [], Tags = task.Tags ?? [], SolutionDescription = task.SolutionDescription,
            ScheduledReminderAt = task.ScheduledReminderAt, IsCriticalReminder = task.IsCriticalReminder, ScheduledReminderSentAt = task.ScheduledReminderSentAt,
            LinkedTaskIds = task.LinkedTaskIds ?? [], IsRecurring = task.IsRecurring, RecurrenceInterval = task.RecurrenceInterval,
            RecurrenceUnit = task.RecurrenceUnit, RecurrenceWeekdays = task.RecurrenceWeekdays ?? [], RecurrenceEndDate = task.RecurrenceEndDate,
            RecurringReminderTime = task.RecurringReminderTime, RecurringReminderWeekdays = task.RecurringReminderWeekdays ?? [],
            RecurrenceSeriesId = task.RecurrenceSeriesId, SkippedAt = task.SkippedAt };

    private static void ApplyRecurrence(TodoTask task, TodoTaskEditWindow dialog)
    {
        task.IsRecurring = dialog.IsRecurring;
        task.RecurrenceInterval = dialog.IsRecurring ? dialog.RecurrenceInterval : 1;
        task.RecurrenceUnit = dialog.IsRecurring ? dialog.RecurrenceUnit : "day";
        task.RecurrenceWeekdays = dialog.IsRecurring ? dialog.RecurrenceWeekdays.ToList() : [];
        task.RecurrenceEndDate = dialog.IsRecurring ? dialog.RecurrenceEndDate : null;
        if (dialog.IsRecurring) task.RecurrenceSeriesId ??= task.Id;
    }

    private void CreateNextRecurringOccurrence(TodoTask completedTask)
    {
        if (!completedTask.IsRecurring) return;
        completedTask.RecurrenceSeriesId ??= completedTask.Id;
        var occurrenceDate = completedTask.CreatedAt.ToLocalTime().Date;
        var nextDate = TodoTaskRecurrencePolicy.GetNextOccurrence(occurrenceDate, completedTask.RecurrenceInterval,
            completedTask.RecurrenceUnit, completedTask.RecurrenceWeekdays, completedTask.RecurrenceEndDate?.ToLocalTime().Date);
        if (nextDate is not { } date) return;
        var existing = FindRecurringOccurrence(completedTask, date);
        if (existing is not null)
        {
            if (existing.CompletedAt is null && (!existing.IsRecurring || string.IsNullOrWhiteSpace(existing.RecurrenceSeriesId)))
            {
                CopyRecurringTemplate(completedTask, existing);
                SaveTodoTasks();
                _todoTaskPanel?.Refresh();
            }
            return;
        }
        var nextAt = new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date));
        var created = _todoTaskStore.Create(completedTask.Title, completedTask.Description, nextAt,
            completedTask.ReminderIntervalMinutes, completedTask.CategoryColor, completedTask.Urls, completedTask.Attachments);
        var next = FromTodoTaskEntry(created);
        next.Checklist = completedTask.Checklist.Select(entry => entry with { IsCompleted = false }).ToList();
        next.Tags = completedTask.Tags.ToList();
        next.IsRecurring = true;
        next.IsCriticalReminder = completedTask.IsCriticalReminder;
        next.RecurrenceInterval = completedTask.RecurrenceInterval;
        next.RecurrenceUnit = completedTask.RecurrenceUnit;
        next.RecurrenceWeekdays = completedTask.RecurrenceWeekdays.ToList();
        next.RecurrenceEndDate = completedTask.RecurrenceEndDate;
        next.RecurringReminderTime = completedTask.RecurringReminderTime;
        next.RecurringReminderWeekdays = completedTask.RecurringReminderWeekdays.ToList();
        next.RecurrenceSeriesId = completedTask.RecurrenceSeriesId ?? completedTask.Id;
        next.LinkedTaskIds = [];
        _todoTasks.Add(next);
        SaveTodoTasks();
        RecordTodoTaskChange("criada", next, $"Próxima ocorrência recorrente agendada para {date:dd/MM/yyyy}: {TodoTaskDisplay.Reference(next)} {next.Title}");
    }

    private void EnsureRecurringOccurrences()
    {
        var changed = AssignLegacyRecurrenceSeriesIds();
        var tasks = _todoTasks.Select(ToTodoTaskEntry).ToArray();
        foreach (var source in TodoTaskRecurrencePolicy.FindCompletedRecurringTasksWithoutPendingOccurrence(tasks))
        {
            var nextDate = TodoTaskRecurrencePolicy.GetNextOccurrence(source.CreatedAt.ToLocalTime().Date,
                source.RecurrenceInterval, source.RecurrenceUnit, source.RecurrenceWeekdays,
                source.RecurrenceEndDate?.ToLocalTime().Date);
            if (nextDate is not { } date) continue;
            var sourceTask = _todoTasks.FirstOrDefault(task => task.Id == source.Id);
            if (sourceTask is null) continue;
            var existing = FindRecurringOccurrence(sourceTask, date);
            if (existing is not null)
            {
                if (existing.CompletedAt is null && (!existing.IsRecurring || string.IsNullOrWhiteSpace(existing.RecurrenceSeriesId)))
                {
                    CopyRecurringTemplate(sourceTask, existing);
                    changed = true;
                }
                continue;
            }

            sourceTask.RecurrenceSeriesId ??= sourceTask.Id;
            var nextAt = new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date));
            var created = _todoTaskStore.Create(sourceTask.Title, sourceTask.Description, nextAt,
                sourceTask.ReminderIntervalMinutes, sourceTask.CategoryColor, sourceTask.Urls, sourceTask.Attachments);
            var next = FromTodoTaskEntry(created);
            CopyRecurringTemplate(sourceTask, next);
            _todoTasks.Add(next);
            changed = true;
        }

        if (changed) SaveTodoTasks();
    }

    private bool AssignLegacyRecurrenceSeriesIds()
    {
        var changed = false;
        foreach (var group in _todoTasks.Where(task => task.IsRecurring && string.IsNullOrWhiteSpace(task.RecurrenceSeriesId))
                     .GroupBy(task => $"{task.Title}\u001f{task.Description}", StringComparer.OrdinalIgnoreCase))
        {
            var remaining = group.OrderBy(task => task.CreatedAt).ToList();
            while (remaining.Count > 0)
            {
                var current = remaining[0];
                remaining.RemoveAt(0);
                var seriesId = current.Id;
                current.RecurrenceSeriesId = seriesId;
                changed = true;
                while (current.IsRecurring)
                {
                    var nextDate = TodoTaskRecurrencePolicy.GetNextOccurrence(current.CreatedAt.ToLocalTime().Date,
                        current.RecurrenceInterval, current.RecurrenceUnit, current.RecurrenceWeekdays,
                        current.RecurrenceEndDate?.ToLocalTime().Date);
                    if (nextDate is not { } date) break;
                    var nextIndex = remaining.FindIndex(candidate => candidate.CreatedAt.ToLocalTime().Date == date.Date);
                    if (nextIndex < 0) break;
                    current = remaining[nextIndex];
                    remaining.RemoveAt(nextIndex);
                    current.RecurrenceSeriesId = seriesId;
                    changed = true;
                }
            }
        }
        return changed;
    }

    private TodoTask? FindRecurringOccurrence(TodoTask source, DateTime date)
    {
        return _todoTasks.FirstOrDefault(candidate => candidate.Id != source.Id && candidate.CreatedAt.ToLocalTime().Date == date.Date &&
            (!string.IsNullOrWhiteSpace(source.RecurrenceSeriesId)
                ? string.Equals(candidate.RecurrenceSeriesId, source.RecurrenceSeriesId, StringComparison.Ordinal) ||
                  string.IsNullOrWhiteSpace(candidate.RecurrenceSeriesId) &&
                  string.Equals(candidate.Title, source.Title, StringComparison.Ordinal) &&
                  string.Equals(candidate.Description, source.Description, StringComparison.Ordinal)
                : string.IsNullOrWhiteSpace(candidate.RecurrenceSeriesId) &&
                  string.Equals(candidate.Title, source.Title, StringComparison.Ordinal) &&
                  string.Equals(candidate.Description, source.Description, StringComparison.Ordinal)));
    }

    private static void CopyRecurringTemplate(TodoTask source, TodoTask target)
    {
        target.Title = source.Title;
        target.Description = source.Description;
        target.ReminderIntervalMinutes = source.ReminderIntervalMinutes;
        target.LastReminderAt = null;
        target.ScheduledReminderAt = source.ScheduledReminderAt;
        target.ScheduledReminderSentAt = null;
        target.IsCriticalReminder = source.IsCriticalReminder;
        target.CategoryColor = source.CategoryColor;
        target.Urls = source.Urls;
        target.Attachments = source.Attachments;
        target.Checklist = source.Checklist.Select(item => item with { IsCompleted = false }).ToList();
        target.Tags = source.Tags.ToList();
        target.IsRecurring = source.IsRecurring;
        target.RecurrenceInterval = source.RecurrenceInterval;
        target.RecurrenceUnit = source.RecurrenceUnit;
        target.RecurrenceWeekdays = source.RecurrenceWeekdays.ToList();
        target.RecurrenceEndDate = source.RecurrenceEndDate;
        target.RecurringReminderTime = source.RecurringReminderTime;
        target.RecurringReminderWeekdays = source.RecurringReminderWeekdays.ToList();
        target.RecurrenceSeriesId = source.RecurrenceSeriesId ?? source.Id;
        target.LinkedTaskIds = [];
    }

    private void ApplyEditedRecurringTaskToPendingOccurrences(TodoTask source)
    {
        if (string.IsNullOrWhiteSpace(source.RecurrenceSeriesId)) return;
        foreach (var future in _todoTasks.Where(candidate => candidate.Id != source.Id && candidate.CompletedAt is null &&
                     string.Equals(candidate.RecurrenceSeriesId, source.RecurrenceSeriesId, StringComparison.Ordinal)))
        {
            var previous = ToTodoTaskEntry(future);
            CopyRecurringTemplate(source, future);
            var updated = ToTodoTaskEntry(future);
            if (previous != updated)
                RecordTodoTaskChange("atualizada pela recorrência", future,
                    $"Configuração da série recorrente atualizada: {TodoTaskDisplay.Reference(future)} {future.Title}");
        }
    }

    private void UpdateTodoTaskLinks(TodoTask task, IReadOnlyList<string> linkedTaskIds)
    {
        var nextIds = linkedTaskIds.Where(id => !string.Equals(id, task.Id, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).ToArray();
        var nextSet = nextIds.ToHashSet(StringComparer.Ordinal);
        var previousSet = task.LinkedTaskIds.ToHashSet(StringComparer.Ordinal);
        foreach (var linked in _todoTasks.Where(candidate => previousSet.Contains(candidate.Id) || nextSet.Contains(candidate.Id)))
        {
            if (nextSet.Contains(linked.Id))
            {
                if (!linked.LinkedTaskIds.Contains(task.Id, StringComparer.Ordinal)) linked.LinkedTaskIds.Add(task.Id);
            }
            else linked.LinkedTaskIds.RemoveAll(id => string.Equals(id, task.Id, StringComparison.Ordinal));
        }
        task.LinkedTaskIds = nextIds.ToList();
    }

    private async Task TransformClipboardAsync(VoiceCommandInvocation? voiceCommand = null)
    {
        if (_conversionRunning) return;
        _conversionRunning = true;
        try
        {
            var input = await _clipboard.TryGetTextAsync();
            if (input is null)
            {
                Notify("JMD", "O clipboard não contém texto Unicode.", false);
                return;
            }
            if (_conversionGuard.TryGetOriginalForConvertedValue(input, out var originalValue))
            {
                Notify("JMD", $"Esse valor já foi convertido para SQL IN. Valor original: {originalValue}", true);
                return;
            }

            var result = FormatText(input);
            if (result.Success && !await _clipboard.TrySetTextAsync(result.Value!))
                result = TransformationResult.Fail("Não foi possível gravar o resultado no clipboard.");
            if (result.Success && !string.Equals(await _clipboard.TryGetTextAsync(), result.Value, StringComparison.Ordinal))
                result = TransformationResult.Fail("O Windows não confirmou a atualização do clipboard. O resultado não foi aplicado.");
            if (result.Success)
            {
                _conversionGuard.Remember(input, result.Value!);
                var historyId = RecordHistory("Montar SQL IN", input, result, voiceCommand);
                var successMessage = WithConversionCounts("Lista formatada para SQL IN e pronta para colar.", result.InputItemCount, result.OutputItemCount);
                Notify("JMD", successMessage, true, historyId);
                return;
            }
            var message = result.Success
                ? WithConversionCounts("Lista formatada para SQL IN e pronta para colar.", result.InputItemCount, result.OutputItemCount)
                : result.Error ?? "Não foi possível converter a lista.";
            Notify("JMD", message, result.Success);
        }
        catch (Exception exception) { Notify("JMD", $"Falha ao transformar o clipboard: {exception.Message}", false); }
        finally { _conversionRunning = false; }
    }

    private async Task TransformSelectionAsync(VoiceCommandInvocation? voiceCommand = null)
    {
        if (_conversionRunning) return;
        _conversionRunning = true;
        try
        {
            var result = await _selectionTransformer.ExecuteAsync(FormatTextForExecution);
            if (result.Success && result.BeforeValue is not null && result.AfterValue is not null)
                _conversionGuard.Remember(result.BeforeValue, result.AfterValue);
            var historyId = result.Success ? RecordSelectionHistory(result, voiceCommand) : null;
            var message = result.Success
                ? WithConversionCounts(result.Message, result.InputItemCount, result.OutputItemCount)
                : result.Message;
            Notify("JMD", message, result.Success, historyId);
        }
        catch (Exception exception) { Notify("JMD", $"Falha ao substituir a seleção: {exception.Message}", false); }
        finally { _conversionRunning = false; }
    }

    private long? RecordHistory(string commandName, string beforeValue, TransformationResult result, VoiceCommandInvocation? voiceCommand = null)
    {
        if (!result.Success || result.Value is null || _historyStore is null) return null;
        try
        {
            if (voiceCommand is not null)
                return RecordCommandHistory(commandName, beforeValue, result.Value, voiceCommand);
            else if (_historyRecorder?.RecordIfSuccessful(commandName, beforeValue, result, GetConversionSource()) == true)
            {
                RefreshHistory();
                return _historyStore.GetLatest()?.Id;
            }
            return null;
        }
        catch (Exception exception)
        {
            SetStatus($"Conversão concluída, mas não foi possível salvar no histórico: {exception.Message}", false);
            return null;
        }
    }

    private long? RecordSelectionHistory(SelectionTransformResult result, VoiceCommandInvocation? voiceCommand = null)
    {
        if (!result.Success || result.BeforeValue is null || result.AfterValue is null || _historyStore is null) return null;
        try
        {
            var commandName = result.UsedClipboardFallback
                ? "Formatar clipboard (atalho de seleção)"
                : "Substituir seleção (SQL IN)";
            if (voiceCommand is not null)
                return RecordCommandHistory(commandName, result.BeforeValue, result.AfterValue, voiceCommand);
            else if (_historyRecorder?.RecordIfSuccessful(commandName, result, GetConversionSource()) == true)
            {
                RefreshHistory();
                return _historyStore.GetLatest()?.Id;
            }
            return null;
        }
        catch (Exception exception)
        {
            SetStatus($"Conversão concluída, mas não foi possível salvar no histórico: {exception.Message}", false);
            return null;
        }
    }

    private long? RecordCommandHistory(string commandName, string beforeValue, string afterValue,
        VoiceCommandInvocation? voiceCommand = null, bool isFailure = false, string? failureDetails = null, string? taskId = null,
        string? details = null)
    {
        if (_historyStore is null) return null;
        var historyCommandName = voiceCommand is null
            ? commandName
            : $"Ativação por voz (Jey) - {voiceCommand.CommandName}" +
              (string.IsNullOrWhiteSpace(voiceCommand.MatchedPhrase) ? string.Empty : $" · frase: {voiceCommand.MatchedPhrase}");
        var executionContext = _commandExecutionContext.Value;
        if (executionContext is not null)
            historyCommandName += $" · {executionContext.FilterDescription}";
        var historyId = _historyStore.Add(historyCommandName, beforeValue, afterValue,
            source: GetConversionSource(), isVoiceTriggered: voiceCommand is not null,
            voiceTranscript: voiceCommand?.Transcript, voiceAudioWav: voiceCommand?.AudioWav,
            voiceDurationMilliseconds: voiceCommand?.DebugInfo?.DurationMilliseconds,
            voiceCutMilliseconds: voiceCommand?.DebugInfo?.CutMilliseconds,
            voiceTranscriptionAudioWav: voiceCommand?.DebugInfo?.TranscriptionAudioWav,
            portugueseTranscriptionTimeMilliseconds: voiceCommand?.DebugInfo?.PortugueseTranscriptionTimeMilliseconds,
            englishTranscriptionTimeMilliseconds: voiceCommand?.DebugInfo?.EnglishTranscriptionTimeMilliseconds,
            isFailure: isFailure,
            failureDetails: failureDetails,
            taskId: taskId,
            details: details);
        if (executionContext is not null) executionContext.HistoryRecorded = true;
        RefreshHistory();
        return historyId;
    }

    private void RefreshHistory()
    {
        if (_historyStore is null) return;
        try
        {
            var query = HistorySearchBox?.Text ?? string.Empty;
            var totalEntries = _historyStore.CountSearch(query);
            _historyPageCount = (totalEntries + HistoryPageSize - 1) / HistoryPageSize;
            _historyPageIndex = Math.Clamp(_historyPageIndex, 0, Math.Max(0, _historyPageCount - 1));
            var entries = _historyStore.SearchPage(query, HistoryPageSize, _historyPageIndex)
                .Select(entry => new HistoryDisplayEntry(
                    entry.Id,
                    entry.CommandName,
                    entry.BeforeValue,
                    entry.AfterValue,
                    entry.OccurredAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture),
                    FormatSourceDisplay(entry.ApplicationName, entry.WindowTitle),
                    entry.Source == "JMDroid"
                        ? $"JMDroid · {entry.SourceDeviceName ?? "Celular sem nome"}"
                        : "APP",
                    entry.IsVoiceTriggered,
                    entry.VoiceTranscript ?? "Transcrição indisponível",
                    entry.HasVoiceAudio,
                    entry.IsVoiceTriggered && entry.CommandName.StartsWith("Ativação por voz (Jey) - ", StringComparison.Ordinal),
                    entry.VoiceDurationMilliseconds is not null || entry.VoiceCutMilliseconds is not null || entry.HasVoiceTranscriptionAudio || entry.PortugueseTranscriptionTimeMilliseconds is not null || entry.EnglishTranscriptionTimeMilliseconds is not null,
                    entry.VoiceDurationMilliseconds is { } duration ? $"Duração total: {duration} ms" : "Duração total: indisponível",
                    $"Tempo por chamada: Português {FormatElapsed(entry.PortugueseTranscriptionTimeMilliseconds)} · Inglês {FormatElapsed(entry.EnglishTranscriptionTimeMilliseconds)}",
                    entry.VoiceCutMilliseconds is { } cut ? $"Milissegundo do corte: {cut} ms" : "Milissegundo do corte: indisponível",
                    entry.HasVoiceTranscriptionAudio,
                    new HistoryAudioPlaybackRequest(entry.Id, false),
                    new HistoryAudioPlaybackRequest(entry.Id, true),
                    HistoryEntryDisplayPolicy.IsApplicationLaunch(entry.CommandName, entry.BeforeValue, entry.AfterValue),
                    HistoryEntryDisplayPolicy.IsWorkflowExecution(entry.CommandName),
                    HistoryEntryDisplayPolicy.IsVersionUpdate(entry.CommandName),
                    entry.CommandName.StartsWith("Tarefa ", StringComparison.OrdinalIgnoreCase),
                    entry.IsFailure,
                    entry.FailureDetails ?? string.Empty,
                    entry.Details ?? string.Empty,
                    entry.CommandName.EndsWith(DraftStack.SavedCommandName, StringComparison.Ordinal),
                    entry.CommandName.EndsWith(DraftStack.RestoredCommandName, StringComparison.Ordinal),
                    entry.Id == _historyTargetId))
                .ToList();
            HistoryItemsControl.ItemsSource = entries;
            HistoryScrollViewer.ScrollToTop();
            HistoryPageText.Text = _historyPageCount == 0
                ? "Página 0 de 0"
                : $"Página {_historyPageIndex + 1} de {_historyPageCount}";
            PreviousHistoryPageButton.IsEnabled = _historyPageIndex > 0;
            NextHistoryPageButton.IsEnabled = _historyPageIndex + 1 < _historyPageCount;
            HistoryEmptyText.Text = entries.Count == 0
                ? string.IsNullOrWhiteSpace(HistorySearchBox?.Text) ? "Nenhuma conversão ou alteração de tarefa registrada." : "Nenhum resultado para essa busca."
                : string.Empty;
            HistoryEmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception exception)
        {
            HistoryItemsControl.ItemsSource = null;
            _historyPageCount = 0;
            HistoryPageText.Text = "Página 0 de 0";
            PreviousHistoryPageButton.IsEnabled = false;
            NextHistoryPageButton.IsEnabled = false;
            HistoryEmptyText.Text = "Não foi possível consultar o histórico.";
            HistoryEmptyText.Visibility = Visibility.Visible;
            SetStatus($"Falha ao consultar o histórico: {exception.Message}", false);
        }
    }

    private void HistorySearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _historyPageIndex = 0;
        RefreshHistory();
    }

    private void PreviousHistoryPage_Click(object sender, RoutedEventArgs e)
    {
        if (_historyPageIndex == 0) return;
        _historyPageIndex--;
        RefreshHistory();
    }

    private void NextHistoryPage_Click(object sender, RoutedEventArgs e)
    {
        if (_historyPageIndex + 1 >= _historyPageCount) return;
        _historyPageIndex++;
        RefreshHistory();
    }

    private async void CopyHistoryValue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string value }) return;
        try
        {
            if (await _clipboard.TrySetTextAsync(value) &&
                string.Equals(await _clipboard.TryGetTextAsync(), value, StringComparison.Ordinal))
                SetStatus("Valor copiado para a área de transferência.", true);
            else
                SetStatus("Não foi possível copiar o valor para a área de transferência.", false);
        }
        catch (Exception exception)
        {
            SetStatus($"Falha ao copiar o valor: {exception.Message}", false);
        }
    }

    private void PlayHistoryAudio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HistoryAudioPlaybackRequest request }) return;
        try
        {
            var audio = request.IsTranscriptionAudio
                ? _historyStore?.GetVoiceTranscriptionAudio(request.HistoryId)
                : _historyStore?.GetVoiceAudio(request.HistoryId);
            if (audio is null)
            {
                SetStatus("O áudio deste registro não está disponível.", false);
                return;
            }

            StopHistoryAudioPlayback();
            var path = Path.Combine(Path.GetTempPath(), $"JMD-history-{Guid.NewGuid():N}.wav");
            File.WriteAllBytes(path, audio);
            var player = new MediaPlayer();
            _historyAudioPlayer = player;
            _historyAudioPlaybackPath = path;
            player.MediaOpened += (_, _) =>
            {
                if (ReferenceEquals(_historyAudioPlayer, player)) player.Play();
            };
            player.MediaEnded += (_, _) =>
            {
                if (ReferenceEquals(_historyAudioPlayer, player)) StopHistoryAudioPlayback();
            };
            player.MediaFailed += (_, args) =>
            {
                if (!ReferenceEquals(_historyAudioPlayer, player)) return;
                SetStatus($"Não foi possível reproduzir o áudio: {args.ErrorException.Message}", false);
                StopHistoryAudioPlayback();
            };
            player.Open(new Uri(path, UriKind.Absolute));
            SetStatus(request.IsTranscriptionAudio ? "Reproduzindo o trecho enviado à transcrição." : "Reproduzindo áudio do comando de voz.", true);
        }
        catch (Exception exception)
        {
            StopHistoryAudioPlayback();
            SetStatus($"Não foi possível reproduzir o áudio: {exception.Message}", false);
        }
    }

    private void StopHistoryAudioPlayback()
    {
        var player = _historyAudioPlayer;
        _historyAudioPlayer = null;
        if (player is not null)
        {
            player.Stop();
            player.Close();
        }

        var path = _historyAudioPlaybackPath;
        _historyAudioPlaybackPath = null;
        if (path is null) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SaveHistoryRetention_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(HistoryRetentionBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var days) || days is < 1 or > 3650)
        {
            SetStatus("Informe um prazo entre 1 e 3650 dias.", false);
            return;
        }
        try
        {
            _settings.HistoryRetentionDays = days;
            _settingsStore.Save(_settings);
            _historyStore?.DeleteOlderThan(days);
            RefreshHistory();
            SetStatus($"Histórico configurado para manter {days} dias.", true);
        }
        catch (Exception exception)
        {
            SetStatus($"Não foi possível salvar a retenção do histórico: {exception.Message}", false);
        }
    }

    private sealed record VoiceCommandMatch(string CommandId, IReadOnlyDictionary<string, string> Variables, string MatchedPhrase);
    private sealed record VoiceCommandInvocation(string CommandName, string Transcript, byte[] AudioWav, VoiceCaptureDebugInfo? DebugInfo,
        IReadOnlyDictionary<string, string>? Variables = null, string? MatchedPhrase = null);
    private sealed record WakeRecognitionHistoryRow(string Time, string Message);
    private sealed record HistoryAudioPlaybackRequest(long HistoryId, bool IsTranscriptionAudio);

    private sealed record HistoryDisplayEntry(
        long Id,
        string CommandName,
        string BeforeValue,
        string AfterValue,
        string DisplayDate,
        string SourceDisplay,
        string SourceOriginDisplay,
        bool IsVoiceTriggered,
        string VoiceTranscript,
        bool HasVoiceAudio,
        bool IsVoiceCommand,
        bool HasVoiceDebugInfo,
        string VoiceDebugSummary,
        string VoiceTranscriptionTimeDisplay,
        string VoiceCutDisplay,
        bool HasVoiceTranscriptionAudio,
        HistoryAudioPlaybackRequest OriginalAudioRequest,
        HistoryAudioPlaybackRequest TranscriptionAudioRequest,
        bool IsApplicationLaunch,
        bool IsWorkflowExecution,
        bool IsVersionUpdate,
        bool IsTaskAction,
        bool IsFailure,
        string FailureDetails,
        string WorkflowDetails,
        bool IsDraftSaved,
        bool IsDraftRestored,
        bool IsNotificationTarget)
    {
        public string VersionChangeDisplay => $"v{BeforeValue} → v{AfterValue}";
        public bool HasWorkflowDetails => !string.IsNullOrWhiteSpace(WorkflowDetails);
    }

    private static string FormatSourceDisplay(string? applicationName, string? windowTitle)
    {
        var parts = new[] { applicationName, windowTitle }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join(" · ", parts);
    }

    private ConversionSource? GetConversionSource() => ForegroundWindowDetails.Read(_previousWindow);

    private TransformationResult FormatText(string input) => _transformation.Transform(input, _settings.PreferredDelimiter);

    private TransformationResult FormatTextForExecution(string input)
        => _conversionGuard.TransformUnlessAlreadyConverted(input, FormatText);

    private async void CommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        HideToBackground();
        if (_settings.DisabledCommands.Contains(id))
        {
            Notify("JMD", "Esse comando está desativado. Ative-o em Gerenciar atalhos.", false);
            return;
        }
        if (id == "clipboard") await TransformClipboardAsync();
        else if (id == "selection")
        {
            await TransformSelectionFromPaletteAsync();
        }
        else if (id is "upperCase" or "lowerCase" or "titleCase") await TransformTextCaseFromPaletteAsync(id);
        else if (id is "jsonPretty" or "jsonCompact")
        {
            await TransformStructuredDataFromPaletteAsync(id == "jsonPretty" ? StructuredDataLayout.Pretty : StructuredDataLayout.Compact);
        }
        else if (id == "snippets") await InsertSavedSnippetAsync();
        else if (id == "saveSnippet") await CaptureSnippetAsync();
        else if (id == "createCustomShortcut") CreateCustomShortcutFromDialog();
        else if (id == "draftSave") await SaveDraftAsync();
        else if (id == "draftRestore") await RestoreDraftAsync();
        else if (id == "repeatNotification") RepeatRecentNotification();
        else if (id == "searchFiles") await SearchFilesAsync();
        else if (id == "applicationUsageReport") ShowApplicationUsageReport();
        else if (id == "todoCreate") await CreateTodoTaskAsync();
        else if (id == "todoAppendSelection") await AppendSelectionToTodoTaskAsync();
        else if (id == "todoPanel") ShowTodoTaskPanel();
        else if (id == "todoPanelClose") _todoTaskPanel?.Hide();
        else if (id == "screenShare") await StartAndroidScreenShareFromDesktopAsync();
        else if (id == "desktopScreenShare") await ToggleDesktopScreenShareFromDesktopAsync();
        else if (id == "about") AboutMenuItem_Click(this, new RoutedEventArgs());
        else if (id == "checkUpdates")
        {
            AboutMenuItem_Click(this, new RoutedEventArgs());
            CheckUpdatesButton_Click(this, new RoutedEventArgs());
        }
        else if (SystemPowerCommandCatalog.TryGet(id, out var powerCommand))
        {
            if (ExecuteSystemPowerCommand(id))
                RecordActionHistory(powerCommand.Name, string.Empty, powerCommand.Description);
        }
        else if (_settings.CustomShortcuts.FirstOrDefault(shortcut => shortcut.Id == id) is { } customShortcut)
            await RunCustomWorkflowAsync(customShortcut);
    }

    private void ManageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_navigation.CurrentPage == AppPage.ShortcutSettings &&
            (SqlInTestPage.Visibility == Visibility.Visible || SnippetManagementPage.Visibility == Visibility.Visible))
        {
            ShowShortcutSettings();
            return;
        }
        if (_navigation.CurrentPage != AppPage.Palette)
        {
            ShowPalette();
            return;
        }
        ShowShortcutSettings();
    }

    public void ShowShortcutSettings()
    {
        CancelInlineShortcutEdit();
        _navigation.ShowShortcutSettings();
        BuildSettingsPanel();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Visible;
        AndroidSettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Visible;
        FooterHints.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "Gerenciar atalhos";
        PageSubtitle.Text = "Configure os comandos e combinações globais";
        PauseConfiguredShortcuts();
        RefreshShortcutStatuses();
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ShowWorkflowSettingsPage()
    {
        _navigation.ShowShortcutSettings();
        BuildWorkflowSettingsPanel();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Visible;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Visible;
        FooterHints.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "Workflows personalizados";
        PageSubtitle.Text = "Crie fluxos de ações e gerencie as variáveis usadas por eles";
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ShortcutToolsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;
        if (id is "clipboard" or "selection") ShowSqlInTestPage();
        else ShowSnippetManagementPage();
    }

    private void ShowSqlInTestPage()
    {
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Visible;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Visible;
        FooterHints.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos atalhos";
        PageTitle.Text = "Testar conversão SQL IN";
        PageSubtitle.Text = "Ferramenta vinculada ao comando Formatar clipboard";
    }

    private void ShowSnippetManagementPage()
    {
        BuildSnippetManagementPage();
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Visible;
        HistoryPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Visible;
        FooterHints.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos atalhos";
        PageTitle.Text = "Textos salvos";
        PageSubtitle.Text = "Gerencie os textos usados pelos comandos de inserção";
    }

    private void BackToShortcutSettings_Click(object sender, RoutedEventArgs e)
        => ShowShortcutSettings();

    private void RetryShortcuts_Click(object sender, RoutedEventArgs e)
    {
        RegisterConfiguredShortcuts(resetRegistrations: true);
        RefreshCommandStatuses();
        RefreshShortcutStatuses();
        SetStatus("Estado dos atalhos atualizado.", true);
    }

    private void SetVoiceWakeWordEnabled(bool enabled)
    {
        if (enabled)
        {
            try { StartVoiceWakeWord(); }
            catch (Exception exception)
            {
                StopVoiceWakeWord();
                DisableVoiceWakeWordPreference();
                SetVoiceWakeWordUnavailable(exception);
                return;
            }
        }
        else StopVoiceWakeWord();

        _settings.VoiceWakeWordEnabled = enabled;
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(enabled ? "Ativação por voz local ativada." : "Ativação por voz desativada; o JMD não está ouvindo o microfone.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StopVoiceWakeWord();
            DisableVoiceWakeWordPreference();
            SetStatus("Não foi possível salvar a opção “Ativar Jey”.", false, exception.ToString());
        }
    }

    private void DisableVoiceWakeWordPreference()
    {
        _settings.VoiceWakeWordEnabled = false;
        UpdateVoiceWakeWordToggle(false);
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private void SetVoiceWakeWordUnavailable(Exception exception)
    {
        _settings.VoiceWakeWordEnabled = false;
        UpdateVoiceWakeWordToggle(false);
        SetStatus("Ativar Jey não iniciou. Confira o modelo local e o acesso ao microfone.", false, exception.ToString());
    }

    private void StartVoiceWakeWord()
    {
        StopVoiceWakeWord();
        var service = new VoiceWakeWordService(
            _settings.JeyPortugueseModel,
            _settings.JeyEnglishModel,
            _settings.JeyWakeWordClosedGrammarEnabled,
            _settings.JeyWakeWordMinimumConfidencePercent,
            _settings.JeyCommandClosedGrammarEnabled,
            _settings.JeyCommandMinimumConfidencePercent,
            _settings.JeyAdditionalWakeWords);
        _voiceWakeWord = service;
        service.SetVoiceCommandPhrases(GetEnabledVoiceCommandPhrases());
        service.DebugEnabled = _settings.VoiceDebugEnabled;
        service.WakeWordRecognitionDebugEnabled = _settings.VoiceWakeRecognitionDebugEnabled;
        service.WakeWordProcessingStarted += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voiceWakeWord, service) || !_settings.VoiceWakeWordEnabled) return;
            _wakeWordTargetWindow = _keyboard.GetForegroundWindow();
            _wakeWordTargetIsEditable = _focusedText.HasEditableTextFocus(_wakeWordTargetWindow);
            _wakeWordTargetCaptured = true;
            ShowJeyProcessingNotification("Jey reconhecido · identificando o comando…");
            ActivationSoundService.PlayJeyRecognized(_settings.JeyRecognizedSound);
        }));
        service.WakeWordProcessingEnded += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ReferenceEquals(_voiceWakeWord, service)) CloseJeyProcessingNotification();
        }));
        service.WakeWordRecognitionDebugUpdated += debugInfo => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voiceWakeWord, service) || !_settings.VoiceWakeRecognitionDebugEnabled) return;
            _audioDebugLatestTranscript = string.IsNullOrWhiteSpace(debugInfo.Transcript)
                ? "Parcial: (sem fala reconhecida)"
                : $"Parcial: {debugInfo.Transcript}";
            UpdateAudioDebugNotification();
            if (debugInfo.IsFinal)
            {
                var heard = string.IsNullOrWhiteSpace(debugInfo.Transcript) ? "(sem transcrição)" : debugInfo.Transcript;
                var confidence = debugInfo.Confidence is { } value
                    ? value.ToString("P0", CultureInfo.CurrentCulture)
                    : "indisponível";
                var decision = debugInfo.WakeWordDetected != true
                    ? "não reconheceu Jey"
                    : debugInfo.ConfidenceAccepted
                        ? "ativação aceita"
                        : $"rejeitada pelo mínimo de {debugInfo.MinimumConfidencePercent}%";
                var grammar = debugInfo.ClosedGrammarEnabled ? "gramática fechada" : "vocabulário aberto";
                AddWakeRecognitionHistoryEntry(
                    $"Vosk ativação ({grammar}): {heard} — confiança {confidence} — {decision}", debugInfo.AudioCapturedAt);
                _wakeRecognitionPartial = string.Empty;
            }
            else
            {
                _wakeRecognitionPartial = debugInfo.Transcript;
            }
            UpdateVoiceRecognitionDebugText();
        }));
        service.WakeWordTranscriptionDebugUpdated += debugInfo => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voiceWakeWord, service) || !_settings.VoiceWakeRecognitionDebugEnabled) return;
            var cut = debugInfo.CutMilliseconds is { } cutMilliseconds
                ? $"; corte em {cutMilliseconds} ms"
                : string.Empty;
            var total = debugInfo.TotalElapsedMilliseconds is { } elapsed ? $" · total real: {elapsed} ms" : string.Empty;
            var message = $"Trecho para transcrição ({debugInfo.AudioDurationMilliseconds} ms{cut}){total}\n" +
                string.Join("\n", debugInfo.Attempts.Select(FormatTranscriptionAttempt));
            AddWakeRecognitionHistoryEntry(message, debugInfo.AudioCapturedAt);
        }));
        service.AudioProcessingFailed += exception => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ReferenceEquals(_voiceWakeWord, service))
                SetStatus($"Falha ao processar áudio do Jey; a escuta continua ativa. {exception.Message}", false, exception.ToString());
        }));
        service.DictationTextRecognized += text => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voiceWakeWord, service)) return;
            if (_keyboard.GetForegroundWindow() != _dictationTargetWindow || !_focusedText.HasEditableTextFocus(_dictationTargetWindow))
            {
                service.StopDictation();
                SetStatus("Transcrição encerrada porque o foco saiu do campo de texto.", false);
                return;
            }
            InsertDictationText(text);
        }));
        service.DictationPartialRecognized += text => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voiceWakeWord, service) || _dictationTargetWindow == IntPtr.Zero) return;
            if (_keyboard.GetForegroundWindow() != _dictationTargetWindow || !_focusedText.HasEditableTextFocus(_dictationTargetWindow))
            {
                service.StopDictation();
                SetStatus("Transcrição encerrada porque o foco saiu do campo de texto.", false);
                return;
            }
            ShowJeyProcessingNotification($"Transcrevendo…\n{text}");
        }));
        service.DictationEnded += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voiceWakeWord, service)) return;
            _dictationTargetWindow = IntPtr.Zero;
            _dictationHasInsertedText = false;
            CloseJeyProcessingNotification();
            SetStatus("Transcrição encerrada após 3 segundos sem fala.", true);
        }));
        service.WakeWordRecognized += (transcript, audioWav, debugInfo) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_settings.VoiceWakeWordEnabled && ReferenceEquals(_voiceWakeWord, service))
            {
                var wakeWordOnly = NormalizeVoicePhrase(transcript).Length == 0;
                var voiceMatch = FindVoiceCommand(transcript);
                var voiceCommandId = voiceMatch?.CommandId;
                if (voiceMatch is not null && transcript is not null)
                {
                    CloseJeyProcessingNotification();
                    var commandName = GetVoiceCommandName(voiceMatch.CommandId);
                    _ = HandleHotkeyAsync(voiceMatch.CommandId, new VoiceCommandInvocation(commandName, transcript, audioWav, debugInfo, voiceMatch.Variables, voiceMatch.MatchedPhrase));
                    return;
                }

                if (wakeWordOnly)
                    ShowJeyProcessingNotification("Jey reconhecido · aguardando o comando…");
                else
                    CloseJeyProcessingNotification();

                try
                {
                    var historyId = _historyStore?.Add("Ativação por voz (Jey)", string.Empty, transcript ?? string.Empty,
                        source: GetConversionSource(), isVoiceTriggered: true, voiceTranscript: transcript,
                        voiceAudioWav: audioWav,
                        voiceDurationMilliseconds: debugInfo?.DurationMilliseconds,
                        voiceCutMilliseconds: debugInfo?.CutMilliseconds,
                        voiceTranscriptionAudioWav: debugInfo?.TranscriptionAudioWav,
                        portugueseTranscriptionTimeMilliseconds: debugInfo?.PortugueseTranscriptionTimeMilliseconds,
                        englishTranscriptionTimeMilliseconds: debugInfo?.EnglishTranscriptionTimeMilliseconds);
                    RefreshHistory();
                    if (wakeWordOnly)
                    {
                        Action<string?, byte[], VoiceCaptureDebugInfo?>? followupHandler = null;
                        followupHandler = (followupTranscript, completeAudio, followupDebugInfo) => Dispatcher.BeginInvoke(new Action(() =>
                        {
                            service.FollowupSpeechCaptured -= followupHandler;
                            if (!_settings.VoiceWakeWordEnabled || !ReferenceEquals(_voiceWakeWord, service) || historyId is null) return;
                            try
                            {
                                _historyStore?.UpdateVoiceCapture(historyId.Value, followupTranscript, completeAudio,
                                    followupDebugInfo?.DurationMilliseconds, followupDebugInfo?.CutMilliseconds,
                                    followupDebugInfo?.TranscriptionAudioWav,
                                    followupDebugInfo?.PortugueseTranscriptionTimeMilliseconds,
                                    followupDebugInfo?.EnglishTranscriptionTimeMilliseconds);
                                RefreshHistory();
                            }
                            catch (Exception exception)
                            {
                                SetStatus($"Jey foi reconhecido, mas não foi possível atualizar a gravação: {exception.Message}", false);
                            }
                        }));
                        service.FollowupSpeechCaptured += followupHandler;
                    }
                }
                catch (Exception exception)
                {
                    SetStatus($"Jey foi reconhecido, mas não foi possível salvar no histórico: {exception.Message}", false);
                }
                if (voiceCommandId != "transcribe" && IsVisible)
                {
                    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                    Activate();
                }
                else if (voiceCommandId == "transcribe")
                {
                    // Keep the foreground text editor active while dictation runs.
                }
                else if (wakeWordOnly)
                {
                    ShowPalette();
                }
                else
                {
                    JeyMenuItem_Click(this, new RoutedEventArgs());
                }
            }
        }));
        service.Start();
    }

    private async Task StartDictationAsync(string? transcript)
    {
        var targetWindow = _wakeWordTargetCaptured ? _wakeWordTargetWindow : _keyboard.GetForegroundWindow();
        var editableFocus = _wakeWordTargetCaptured
            ? _wakeWordTargetIsEditable || _focusedText.HasEditableTextFocus(_wakeWordTargetWindow)
            : _focusedText.HasEditableTextFocus(targetWindow);
        _wakeWordTargetCaptured = false;
        _wakeWordTargetWindow = IntPtr.Zero;
        _wakeWordTargetIsEditable = false;
        if (_voiceWakeWord is null || targetWindow == IntPtr.Zero || !editableFocus)
        {
            Notify("JMD", "Para transcrever, deixe o cursor em um campo de texto editável.", false);
            return;
        }
        if (_keyboard.GetForegroundWindow() != targetWindow)
        {
            if (!SetForegroundWindow(targetWindow))
            {
                Notify("JMD", "Não foi possível voltar para a janela do campo de texto.", false);
                return;
            }
            await Task.Delay(60);
            if (_keyboard.GetForegroundWindow() != targetWindow)
            {
                Notify("JMD", "A janela do campo de texto não está mais ativa.", false);
                return;
            }
        }
        if (!_focusedText.HasEditableTextFocus(targetWindow))
        {
            Notify("JMD", "O foco saiu do campo editável antes de iniciar a transcrição.", false);
            return;
        }

        _dictationTargetWindow = targetWindow;
        _dictationHasInsertedText = false;
        var phrase = _settings.VoicePhrases.TryGetValue("transcribe", out var phrases)
            ? phrases.FirstOrDefault(value => VoicePhrasePolicy.StartsWith(value, transcript))
                ?? phrases.FirstOrDefault(value => VoicePhrasePolicy.Matches(value, transcript))
            : null;
        var initialText = VoicePhrasePolicy.RemovePrefix(phrase, transcript);
        if (!string.IsNullOrWhiteSpace(initialText)) InsertDictationText(initialText);
        _voiceWakeWord.StartDictation();
        ShowJeyProcessingNotification("Transcrevendo…");
        SetStatus("Transcrição do Jey iniciada. Uma pausa de 3 segundos encerra o ditado.", true);
    }

    private void InsertDictationText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (_dictationTargetWindow == IntPtr.Zero || _keyboard.GetForegroundWindow() != _dictationTargetWindow)
        {
            _voiceWakeWord?.StopDictation();
            _dictationTargetWindow = IntPtr.Zero;
            SetStatus("Transcrição encerrada porque o foco saiu do campo de texto.", false);
            return;
        }
        var normalizedText = _dictationHasInsertedText && char.IsLetterOrDigit(text[0]) ? " " + text : text;
        if (!_keyboard.SendUnicodeText(normalizedText))
        {
            _voiceWakeWord?.StopDictation();
            SetStatus("Não foi possível digitar a transcrição no campo ativo.", false);
            return;
        }
        _dictationHasInsertedText = true;
    }

    private void StopVoiceWakeWord()
    {
        CloseJeyProcessingNotification();
        _voiceWakeWord?.Dispose();
        _voiceWakeWord = null;
    }

    private void UpdateVoiceWakeWordToggle(bool enabled)
    {
        _updatingVoiceWakeWordToggle = true;
        VoiceWakeWordToggle.IsChecked = enabled;
        _updatingVoiceWakeWordToggle = false;
    }

    private void HistoryButton_Click(object sender, RoutedEventArgs e)
        => ShowHistory();

    public void ShowHistory() => ShowHistory(null);

    public void ShowHistory(long? historyId)
    {
        _historyTargetId = historyId;
        if (historyId is not null && HistorySearchBox is not null)
            HistorySearchBox.Text = string.Empty;
        _historyPageIndex = historyId is { } targetId && _historyStore is not null
            ? _historyStore.GetPageIndexContaining(targetId, HistorySearchBox?.Text ?? string.Empty, HistoryPageSize)
            : 0;
        _navigation.ShowHistory();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Visible;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Visible;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "Histórico";
        PageSubtitle.Text = "Consulte as conversões recentes";
        RefreshHistory();
        if (historyId is not null)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                HistoryItemsControl.UpdateLayout();
                var entry = HistoryItemsControl.Items.OfType<HistoryDisplayEntry>().FirstOrDefault(item => item.Id == historyId);
                if (entry is not null)
                    (HistoryItemsControl.ItemContainerGenerator.ContainerFromItem(entry) as FrameworkElement)?.BringIntoView();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExtraButton_Click(object sender, RoutedEventArgs e)
    {
        if (ExtraButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = ExtraButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void KeepAwakeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingKeepAwakeToggle || sender is not CheckBox toggle) return;
        var enabled = toggle.IsChecked == true;
        if (!_displayAwake.SetEnabled(enabled))
        {
            _updatingKeepAwakeToggle = true;
            toggle.IsChecked = _displayAwake.IsEnabled;
            _updatingKeepAwakeToggle = false;
            SetStatus("O Windows não aceitou a solicitação para manter a tela ativa.", false);
            return;
        }

        _settings.KeepAwakeEnabled = enabled;
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"A opção foi alterada, mas não foi possível salvar a preferência: {exception.Message}", false);
            return;
        }

        SetStatus(enabled
            ? "Solicitado ao Windows que mantenha a tela e o sistema ativos enquanto o JMD estiver aberto."
            : "A solicitação para manter a tela ativa foi removida.", true);
    }

    private void HideFromCaptureToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingCaptureExclusionToggle || sender is not CheckBox toggle) return;
        var enabled = toggle.IsChecked == true;
        if (!TrySetCaptureExcluded(enabled))
        {
            _ = TrySetCaptureExcluded(_settings.HideFromScreenCapture);
            _updatingCaptureExclusionToggle = true;
            toggle.IsChecked = _settings.HideFromScreenCapture;
            _updatingCaptureExclusionToggle = false;
            SetStatus(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || !enabled
                ? "O Windows não aceitou a solicitação para ocultar a janela em capturas."
                : "Ocultar a janela em capturas requer Windows 10 versão 2004 ou posterior.", false);
            return;
        }

        _settings.HideFromScreenCapture = enabled;
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"A opção foi alterada, mas não foi possível salvar a preferência: {exception.Message}", false);
            return;
        }

        SetStatus(enabled
            ? "A janela do JMD será omitida das capturas compatíveis com o Windows."
            : "A janela do JMD voltou a aparecer nas capturas.", true);
    }

    private bool TrySetCaptureExcluded(bool enabled)
    {
        if (enabled && !ScreenCaptureExclusionPolicy.IsSupported(Environment.OSVersion.Version)) return false;
        var accepted = true;
        foreach (Window window in System.Windows.Application.Current.Windows)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero && !SetWindowDisplayAffinity(handle,
                    enabled ? WindowDisplayAffinityExcludeFromCapture : WindowDisplayAffinityNone))
                accepted = false;
        }
        return accepted;
    }

    internal void PrepareWindowForCaptureExclusion(Window window)
    {
        window.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _settings.HideFromScreenCapture &&
                ScreenCaptureExclusionPolicy.IsSupported(Environment.OSVersion.Version) &&
                !TryRefreshCaptureExclusion(window))
                SetStatus("O Windows não aceitou ocultar uma janela do JMD nas capturas.", false);
        };
    }

    private static bool TryRefreshCaptureExclusion(Window window)
    {
        if (!ScreenCaptureExclusionPolicy.IsSupported(Environment.OSVersion.Version)) return false;
        var handle = new WindowInteropHelper(window).Handle;
        return handle != IntPtr.Zero &&
               SetWindowDisplayAffinity(handle, WindowDisplayAffinityNone) &&
               SetWindowDisplayAffinity(handle, WindowDisplayAffinityExcludeFromCapture);
    }

    private void VoiceWakeWordToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingVoiceWakeWordToggle || sender is not CheckBox toggle) return;
        SetVoiceWakeWordEnabled(toggle.IsChecked == true);
    }

    private void VoiceDebugToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingVoiceDebugToggle || sender is not CheckBox toggle) return;
        _settings.VoiceDebugEnabled = toggle.IsChecked == true;
        if (_voiceWakeWord is not null) _voiceWakeWord.DebugEnabled = _settings.VoiceDebugEnabled;
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(_settings.VoiceDebugEnabled ? "Histórico detalhado de áudio ativado." : "Histórico detalhado de áudio desativado.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _updatingVoiceDebugToggle = true;
            toggle.IsChecked = !_settings.VoiceDebugEnabled;
            _settings.VoiceDebugEnabled = toggle.IsChecked == true;
            _updatingVoiceDebugToggle = false;
            if (_voiceWakeWord is not null) _voiceWakeWord.DebugEnabled = _settings.VoiceDebugEnabled;
            SetStatus($"Não foi possível salvar a opção de depuração do Jey: {exception.Message}", false);
        }
    }

    private void VoiceRecognitionDebugToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingVoiceRecognitionDebugToggle || sender is not CheckBox toggle) return;
        var enabled = toggle.IsChecked == true;
        _settings.VoiceWakeRecognitionDebugEnabled = enabled;
        VoiceRecognitionDebugPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (_voiceWakeWord is not null) _voiceWakeWord.WakeWordRecognitionDebugEnabled = enabled;
        if (enabled)
        {
            _wakeRecognitionHistory.Clear();
            _wakeRecognitionPartial = string.Empty;
            UpdateVoiceRecognitionDebugText();
        }
        try
        {
            _settingsStore.Save(_settings);
            if (enabled) StartAudioDebugSession();
            else StopAudioDebugSession();
            SetStatus(enabled ? "Depuração de reconhecimento ativada." : "Depuração de reconhecimento desativada.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.VoiceWakeRecognitionDebugEnabled = !enabled;
            _updatingVoiceRecognitionDebugToggle = true;
            toggle.IsChecked = !enabled;
            _updatingVoiceRecognitionDebugToggle = false;
            VoiceRecognitionDebugPanel.Visibility = !enabled ? Visibility.Visible : Visibility.Collapsed;
            if (_voiceWakeWord is not null) _voiceWakeWord.WakeWordRecognitionDebugEnabled = !enabled;
            SetStatus($"Não foi possível salvar a opção de depuração: {exception.Message}", false);
        }
    }

    private void StartAudioDebugSession()
    {
        _audioDebugDeadline = DateTimeOffset.Now.AddMinutes(5);
        _audioDebugTimer.Start();
        UpdateAudioDebugSessionUi();
    }

    private void PostponeAudioDebug_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.VoiceWakeRecognitionDebugEnabled) return;
        StartAudioDebugSession();
    }

    private void StopAudioDebug_Click(object sender, RoutedEventArgs e)
    {
        VoiceRecognitionDebugToggle.IsChecked = false;
    }

    private void StopAudioDebugSession()
    {
        _audioDebugTimer.Stop();
        AudioDebugSessionControls.Visibility = Visibility.Collapsed;
        CloseAudioDebugNotification();
    }

    private void AudioDebugTimer_Tick(object? sender, EventArgs e)
    {
        if (DateTimeOffset.Now >= _audioDebugDeadline)
        {
            StopAudioDebug_Click(this, new RoutedEventArgs());
            SetStatus("A depuração de áudio foi encerrada após cinco minutos.", true);
            return;
        }
        UpdateAudioDebugSessionUi();
    }

    private void UpdateAudioDebugSessionUi()
    {
        if (!_settings.VoiceWakeRecognitionDebugEnabled) return;
        var remaining = _audioDebugDeadline - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        var countdown = $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}";
        AudioDebugCountdownText.Text = $"Depuração ativa · encerra em {countdown}";
        AudioDebugSessionControls.Visibility = Visibility.Visible;
        UpdateAudioDebugNotification(countdown);
    }

    private void UpdateAudioDebugNotification(string? countdown = null)
    {
        if (!_settings.VoiceWakeRecognitionDebugEnabled || (IsVisible && JeySettingsPage.IsVisible))
        {
            CloseAudioDebugNotification();
            return;
        }
        if (countdown is null)
        {
            var remaining = _audioDebugDeadline - DateTimeOffset.Now;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            countdown = $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}";
        }
        var message = $"Depuração de áudio ativa · encerra em {countdown}\n{_audioDebugLatestTranscript}";
        if (_audioDebugNotification is { IsVisible: true } current)
        {
            current.UpdateProcessingMessage(message);
            return;
        }
        var notification = new JmdNotificationWindow(message, historyId: null, isProcessing: true,
            stopAudioDebug: () => Dispatcher.BeginInvoke(new Action(() => StopAudioDebug_Click(this, new RoutedEventArgs()))),
            postponeAudioDebug: () => Dispatcher.BeginInvoke(new Action(() => PostponeAudioDebug_Click(this, new RoutedEventArgs()))));
        PrepareWindowForCaptureExclusion(notification);
        _audioDebugNotification = notification;
        notification.Closed += (_, _) =>
        {
            if (ReferenceEquals(_audioDebugNotification, notification)) _audioDebugNotification = null;
        };
        notification.Show();
    }

    private void CloseAudioDebugNotification()
    {
        var notification = _audioDebugNotification;
        _audioDebugNotification = null;
        if (notification?.IsVisible == true) notification.Close();
    }

    private void ClosedWakeWordGrammarToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingJeyModelSettings || sender is not CheckBox toggle) return;
        var enabled = toggle.IsChecked == true;
        var previous = _settings.JeyWakeWordClosedGrammarEnabled;
        if (enabled == previous) return;

        _settings.JeyWakeWordClosedGrammarEnabled = enabled;
        try
        {
            if (_settings.VoiceWakeWordEnabled) StartVoiceWakeWord();
            _settingsStore.Save(_settings);
            SetStatus(enabled
                ? "Gramática fechada do Vosk de ativação ativada."
                : "Gramática fechada do Vosk de ativação desativada.", true);
        }
        catch (Exception exception)
        {
            _settings.JeyWakeWordClosedGrammarEnabled = previous;
            _loadingJeyModelSettings = true;
            toggle.IsChecked = previous;
            _loadingJeyModelSettings = false;
            if (_settings.VoiceWakeWordEnabled)
            {
                try { StartVoiceWakeWord(); }
                catch { }
            }
            SetStatus($"Não foi possível aplicar a gramática fechada: {exception.Message}", false);
        }
    }

    private void JeyAdditionalWakeWords_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingJeyModelSettings || sender is not TextBox textBox) return;
        var previous = _settings.JeyAdditionalWakeWords;
        var updated = textBox.Text;
        if (string.Equals(previous, updated, StringComparison.Ordinal)) return;

        _settings.JeyAdditionalWakeWords = updated;
        try
        {
            if (_settings.VoiceWakeWordEnabled) StartVoiceWakeWord();
            _settingsStore.Save(_settings);
        }
        catch (Exception exception)
        {
            _settings.JeyAdditionalWakeWords = previous;
            _loadingJeyModelSettings = true;
            textBox.Text = previous;
            _loadingJeyModelSettings = false;
            if (_settings.VoiceWakeWordEnabled)
            {
                try { StartVoiceWakeWord(); }
                catch { }
            }
            SetStatus($"Não foi possível aplicar as palavras adicionais do Jey: {exception.Message}", false);
        }
    }

    private void ClosedCommandGrammarToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingJeyModelSettings || sender is not CheckBox toggle) return;
        var enabled = toggle.IsChecked == true;
        var previous = _settings.JeyCommandClosedGrammarEnabled;
        if (enabled == previous) return;

        _settings.JeyCommandClosedGrammarEnabled = enabled;
        try
        {
            if (_settings.VoiceWakeWordEnabled) StartVoiceWakeWord();
            _settingsStore.Save(_settings);
            SetStatus(enabled
                ? "Gramática de comandos ativada; Sherpa usa hotwords e Vosk usa vocabulário restrito."
                : "Gramática de comandos desativada.", true);
        }
        catch (Exception exception)
        {
            _settings.JeyCommandClosedGrammarEnabled = previous;
            _loadingJeyModelSettings = true;
            toggle.IsChecked = previous;
            _loadingJeyModelSettings = false;
            if (_settings.VoiceWakeWordEnabled)
            {
                try { StartVoiceWakeWord(); }
                catch { }
            }
            SetStatus($"Não foi possível aplicar a gramática fechada aos comandos: {exception.Message}", false);
        }
    }

    private void CommandMinimumConfidenceSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var value = (int)Math.Round(e.NewValue);
        UpdateCommandMinimumConfidenceText(value);
        if (_loadingJeyModelSettings || sender is not Slider) return;

        var previous = _settings.JeyCommandMinimumConfidencePercent;
        if (value == previous) return;
        _settings.JeyCommandMinimumConfidencePercent = value;
        if (_voiceWakeWord is not null) _voiceWakeWord.MinimumCommandConfidencePercent = value;
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(value == 0
                ? "Confiança mínima dos comandos desativada."
                : $"Confiança mínima dos comandos ajustada para {value}%.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.JeyCommandMinimumConfidencePercent = previous;
            if (_voiceWakeWord is not null) _voiceWakeWord.MinimumCommandConfidencePercent = previous;
            _loadingJeyModelSettings = true;
            CommandMinimumConfidenceSlider.Value = previous;
            _loadingJeyModelSettings = false;
            SetStatus($"Não foi possível salvar a confiança mínima dos comandos: {exception.Message}", false);
        }
    }

    private void UpdateCommandMinimumConfidenceText(int value)
        => CommandMinimumConfidenceText.Text = value == 0 ? "Desativada" : $"{value}%";

    private void WakeWordMinimumConfidenceSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var value = (int)Math.Round(e.NewValue);
        UpdateWakeWordMinimumConfidenceText(value);
        if (_loadingJeyModelSettings || sender is not Slider) return;

        var previous = _settings.JeyWakeWordMinimumConfidencePercent;
        if (value == previous) return;
        _settings.JeyWakeWordMinimumConfidencePercent = value;
        if (_voiceWakeWord is not null) _voiceWakeWord.MinimumWakeWordConfidencePercent = value;
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(value == 0
                ? "Limite mínimo de confiança desativado."
                : $"Confiança mínima da ativação ajustada para {value}%.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.JeyWakeWordMinimumConfidencePercent = previous;
            if (_voiceWakeWord is not null) _voiceWakeWord.MinimumWakeWordConfidencePercent = previous;
            _loadingJeyModelSettings = true;
            WakeWordMinimumConfidenceSlider.Value = previous;
            _loadingJeyModelSettings = false;
            SetStatus($"Não foi possível salvar a confiança mínima: {exception.Message}", false);
        }
    }

    private void UpdateWakeWordMinimumConfidenceText(int value)
        => WakeWordMinimumConfidenceText.Text = value == 0 ? "Desativada" : $"{value}%";

    private void ClearVoiceRecognitionDebugHistory_Click(object sender, RoutedEventArgs e)
    {
        _wakeRecognitionHistory.Clear();
        _wakeRecognitionPartial = string.Empty;
        UpdateVoiceRecognitionDebugText();
    }

    private void AddWakeRecognitionHistoryEntry(string message, DateTimeOffset? audioCapturedAt = null)
    {
        if (_wakeRecognitionHistory.Count >= MaxWakeRecognitionHistoryEntries)
            _wakeRecognitionHistory.RemoveAt(_wakeRecognitionHistory.Count - 1);
        var timestamp = (audioCapturedAt ?? DateTimeOffset.Now).ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        _wakeRecognitionHistory.Insert(0, new WakeRecognitionHistoryRow(timestamp, message));
        VoiceRecognitionDebugHistory.UpdateLayout();
        VoiceRecognitionDebugScrollViewer.ScrollToTop();
    }

    private static string FormatTranscriptionAttempt(VoiceTranscriptionAttemptDebugInfo attempt)
    {
        var result = !string.IsNullOrWhiteSpace(attempt.Error)
            ? $"erro: {attempt.Error}"
            : string.IsNullOrWhiteSpace(attempt.Transcript) ? "sem transcrição" : $"texto: {attempt.Transcript}";
        var confidence = attempt.Confidence is { } value
            ? value.ToString("P0", CultureInfo.CurrentCulture)
            : "indisponível";
        var selected = attempt.Selected ? " · selecionado" : string.Empty;
        var elapsed = attempt.ElapsedMilliseconds is { } milliseconds ? $" · tempo: {milliseconds} ms" : string.Empty;
        return $"{attempt.Language} · {attempt.Engine}{elapsed}{selected} · confiança estimada: {confidence} · {result}";
    }

    private static string FormatElapsed(int? milliseconds)
        => milliseconds is { } value ? $"{value} ms" : "indisponível";

    private void UpdateVoiceRecognitionDebugText()
    {
        VoiceRecognitionDebugText.Text = string.IsNullOrWhiteSpace(_wakeRecognitionPartial)
            ? "Parcial: (aguardando)"
            : $"Parcial: {_wakeRecognitionPartial}";
    }

    private static void SelectVoiceModel(ComboBox combo, string model)
    {
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, model, StringComparison.Ordinal)) ?? combo.Items[0];
    }

    private void UpdateVoiceModelStatuses()
    {
        UpdateWhisperModelStatus("whisperTiny", WhisperTinyStatusText, DownloadWhisperTinyButton, DeleteWhisperTinyButton);
        UpdateWhisperModelStatus("whisperBase", WhisperBaseStatusText, DownloadWhisperBaseButton, DeleteWhisperBaseButton);
        var gemmaReady = Gemma4Transcriber.IsModelDownloaded;
        var gemmaFilesExist = File.Exists(Gemma4Transcriber.ModelPath) || File.Exists(Gemma4Transcriber.AudioProjectorPath);
        GemmaStatusText.Text = gemmaReady
            ? File.Exists(Gemma4Transcriber.ExecutablePath) ? "Modelo e runtime prontos." : "Modelo baixado; runtime indisponível nesta instalação."
            : gemmaFilesExist ? "Download parcial detectado; remova e tente novamente." : "Ainda não baixado.";
        DownloadGemmaButton.IsEnabled = _downloadingVoiceModel is null && !gemmaReady;
        DeleteGemmaButton.IsEnabled = _downloadingVoiceModel is null && gemmaFilesExist &&
            _settings.JeyPortugueseModel != "gemma4E2B" && _settings.JeyEnglishModel != "gemma4E2B";
        UpdateSherpaModelStatus(VoiceModelOptions.SherpaParakeetPtBr, SherpaPtStatusText, DownloadSherpaPtButton, DeleteSherpaPtButton);
        UpdateSherpaModelStatus(VoiceModelOptions.SherpaZipformerEn, SherpaEnStatusText, DownloadSherpaEnButton, DeleteSherpaEnButton);
        DownloadWhisperTinyButton.IsEnabled &= File.Exists(WhisperCppTranscriber.ExecutablePath);
        DownloadWhisperBaseButton.IsEnabled &= File.Exists(WhisperCppTranscriber.ExecutablePath);
    }

    private void UpdateSherpaModelStatus(string model, TextBlock status, Button download, Button delete)
    {
        var downloaded = SherpaParakeetTranscriber.IsModelDownloaded(model);
        status.Text = downloaded ? "Modelo verificado e instalado." : SherpaParakeetTranscriber.HasAnyModelFiles(model) ? "Download parcial detectado." : "Ainda não baixado.";
        download.IsEnabled = _downloadingVoiceModel is null && !downloaded;
        delete.IsEnabled = _downloadingVoiceModel is null && SherpaParakeetTranscriber.HasAnyModelFiles(model) &&
            _settings.JeyPortugueseModel != model && _settings.JeyEnglishModel != model;
    }

    private void UpdateWhisperModelStatus(string model, TextBlock status, Button download, Button delete)
    {
        var downloaded = WhisperCppTranscriber.IsModelDownloaded(model);
        status.Text = downloaded ? "Modelo verificado e instalado." : "Ainda não baixado.";
        download.IsEnabled = _downloadingVoiceModel is null && !downloaded;
        delete.IsEnabled = _downloadingVoiceModel is null && downloaded &&
            _settings.JeyPortugueseModel != model && _settings.JeyEnglishModel != model;
    }

    private void JeyTranscriptionModel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingJeyModelSettings || sender is not ComboBox combo || combo.SelectedItem is not ComboBoxItem selected) return;
        var requestedModel = selected.Tag as string ?? "vosk";
        if (requestedModel is "whisperTiny" or "whisperBase" && !File.Exists(WhisperCppTranscriber.ExecutablePath))
        {
            SetVoiceModelStatus(requestedModel, "Atualize o JMD para incluir o mecanismo Whisper antes de selecionar este modelo.");
            _loadingJeyModelSettings = true;
            SelectVoiceModel(combo, "vosk");
            _loadingJeyModelSettings = false;
            return;
        }
        if (requestedModel is "whisperTiny" or "whisperBase" && !WhisperCppTranscriber.IsModelDownloaded(requestedModel))
        {
            SetVoiceModelStatus(requestedModel, $"Baixe {GetVoiceModelName(requestedModel)} para habilitar esta opção.");
            _loadingJeyModelSettings = true;
            SelectVoiceModel(combo, "vosk");
            _loadingJeyModelSettings = false;
            return;
        }
        if (requestedModel == "gemma4E2B" && (!File.Exists(Gemma4Transcriber.ExecutablePath) || !Gemma4Transcriber.IsModelDownloaded))
        {
            SetVoiceModelStatus(requestedModel, !File.Exists(Gemma4Transcriber.ExecutablePath)
                ? "O runtime experimental Gemma não está nesta instalação."
                : "Baixe Gemma E2B e o codificador de áudio antes de selecioná-lo.");
            _loadingJeyModelSettings = true;
            SelectVoiceModel(combo, "vosk");
            _loadingJeyModelSettings = false;
            return;
        }
        if (requestedModel is VoiceModelOptions.SherpaParakeetPtBr or VoiceModelOptions.SherpaZipformerEn && !SherpaParakeetTranscriber.IsModelDownloaded(requestedModel))
        {
            SetVoiceModelStatus(requestedModel, $"Baixe {GetVoiceModelName(requestedModel)} para habilitar esta opção.");
            _loadingJeyModelSettings = true;
            SelectVoiceModel(combo, "vosk");
            _loadingJeyModelSettings = false;
            return;
        }

        var settingName = ReferenceEquals(combo, PortugueseModelCombo) ? "pt" : "en";
        var previousModel = settingName == "pt" ? _settings.JeyPortugueseModel : _settings.JeyEnglishModel;
        if (settingName == "pt") _settings.JeyPortugueseModel = requestedModel;
        else _settings.JeyEnglishModel = requestedModel;
        try
        {
            if (_settings.VoiceWakeWordEnabled) StartVoiceWakeWord();
            _settingsStore.Save(_settings);
            SetStatus($"Modelo de transcrição {settingName} atualizado.", true);
        }
        catch (Exception exception)
        {
            if (settingName == "pt") _settings.JeyPortugueseModel = previousModel;
            else _settings.JeyEnglishModel = previousModel;
            _loadingJeyModelSettings = true;
            SelectVoiceModel(combo, previousModel);
            _loadingJeyModelSettings = false;
            if (_settings.VoiceWakeWordEnabled)
            {
                try { StartVoiceWakeWord(); } catch { }
            }
            SetStatus($"Não foi possível aplicar o modelo de transcrição: {exception.Message}", false);
        }
    }

    private async void DownloadVoiceModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string model } || _downloadingVoiceModel is not null) return;
        _downloadingVoiceModel = model;
        var (status, progressBar) = GetVoiceModelControls(model);
        progressBar.Value = 0;
        progressBar.Visibility = Visibility.Visible;
        status.Text = "Conectando ao repositório do modelo…";
        UpdateVoiceModelStatuses();
        var progress = new Progress<WhisperDownloadProgress>(value =>
        {
            if (_downloadingVoiceModel != model) return;
            status.Text = value.Fraction is { } fraction
                ? $"{value.Message} · {fraction:P0}"
                : value.Message;
            progressBar.IsIndeterminate = value.Fraction is null;
            if (value.Fraction is { } current) progressBar.Value = current * 100;
        });
        string? downloadErrorMessage = null;
        try
        {
            if (model == "gemma4E2B")
            {
                var root = Path.GetPathRoot(Gemma4Transcriber.ModelPath);
                if (root is not null && new DriveInfo(root).AvailableFreeSpace < Gemma4Transcriber.EstimatedDownloadBytes + 256L * 1024 * 1024)
                    throw new IOException("São necessários pelo menos 3,5 GiB livres para baixar Gemma E2B.");
                await Gemma4Transcriber.DownloadModelAsync(progress);
            }
            else if (model is VoiceModelOptions.SherpaParakeetPtBr or VoiceModelOptions.SherpaZipformerEn)
            {
                var root = Path.GetPathRoot(SherpaParakeetTranscriber.ModelDirectoryPath(model));
                var expectedBytes = model == VoiceModelOptions.SherpaParakeetPtBr
                    ? SherpaModelDownloads.EstimatedDownloadBytes
                    : SherpaModelDownloads.EnglishEstimatedDownloadBytes;
                if (root is not null && new DriveInfo(root).AvailableFreeSpace < expectedBytes + 128L * 1024 * 1024)
                    throw new IOException($"São necessários pelo menos {expectedBytes / (1024 * 1024)} MiB livres para baixar este modelo Sherpa.");
                await SherpaParakeetTranscriber.DownloadModelAsync(model, progress);
            }
            else
            {
                await WhisperCppTranscriber.DownloadModelAsync(model, progress);
            }
            progressBar.IsIndeterminate = false;
            progressBar.Value = 100;
            status.Text = $"{GetVoiceModelName(model)} instalado e verificado. Selecione-o para português ou inglês.";
        }
        catch (Exception exception)
        {
            progressBar.Visibility = Visibility.Collapsed;
            downloadErrorMessage = exception is InvalidDataException
                ? $"O checksum não confere e o arquivo incompleto foi descartado. {exception.Message}"
                : $"Não foi possível instalar {GetVoiceModelName(model)}: {exception.Message}";
            status.Text = downloadErrorMessage;
        }
        finally
        {
            _downloadingVoiceModel = null;
            UpdateVoiceModelStatuses();
            SetVoiceModelStatus(model, VoiceModelDownloadFeedback.AfterStatusRefresh(
                downloadErrorMessage, status.Text));
        }
    }

    private void DeleteVoiceModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string model }) return;
        if (_settings.JeyPortugueseModel == model || _settings.JeyEnglishModel == model)
        {
            SetVoiceModelStatus(model, $"Selecione outro modelo para {GetVoiceModelName(model)} antes de removê-lo.");
            return;
        }
        try
        {
            if (model == "gemma4E2B")
            {
                if (File.Exists(Gemma4Transcriber.ModelPath)) File.Delete(Gemma4Transcriber.ModelPath);
                if (File.Exists(Gemma4Transcriber.AudioProjectorPath)) File.Delete(Gemma4Transcriber.AudioProjectorPath);
            }
            else if (model is VoiceModelOptions.SherpaParakeetPtBr or VoiceModelOptions.SherpaZipformerEn)
            {
                var directory = SherpaParakeetTranscriber.ModelDirectoryPath(model);
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            else if (File.Exists(WhisperCppTranscriber.ModelPath(model)))
                File.Delete(WhisperCppTranscriber.ModelPath(model));
            UpdateVoiceModelStatuses();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetVoiceModelStatus(model, $"Não foi possível remover {GetVoiceModelName(model)}: {exception.Message}");
        }
    }

    private (TextBlock Status, System.Windows.Controls.ProgressBar Progress) GetVoiceModelControls(string model) => model switch
    {
        "whisperTiny" => (WhisperTinyStatusText, WhisperTinyDownloadProgress),
        "whisperBase" => (WhisperBaseStatusText, WhisperBaseDownloadProgress),
        "gemma4E2B" => (GemmaStatusText, GemmaDownloadProgress),
        "sherpaParakeetPtBr" => (SherpaPtStatusText, SherpaPtDownloadProgress),
        "sherpaZipformerEn" => (SherpaEnStatusText, SherpaEnDownloadProgress),
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, "Modelo não pode ser baixado.")
    };

    private void SetVoiceModelStatus(string model, string message)
    {
        if (model == "gemma4E2B") GemmaStatusText.Text = message;
        else if (model == "whisperTiny") WhisperTinyStatusText.Text = message;
        else if (model == "whisperBase") WhisperBaseStatusText.Text = message;
        else if (model == VoiceModelOptions.SherpaParakeetPtBr) SherpaPtStatusText.Text = message;
        else if (model == VoiceModelOptions.SherpaZipformerEn) SherpaEnStatusText.Text = message;
    }

    private static string GetVoiceModelName(string model) => model switch
    {
        "whisperTiny" => "Whisper Tiny",
        "whisperBase" => "Whisper Base",
        "gemma4E2B" => "Gemma E2B",
        "sherpaParakeetPtBr" => "Sherpa Parakeet pt-BR",
        "sherpaZipformerEn" => "Sherpa Zipformer inglês",
        _ => "Vosk"
    };

    private void SelectBenchmarkAudio_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkRecorder is not null || _benchmarkRunning) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Selecionar áudio base para o benchmark",
            Filter = "Arquivos de áudio|*.wav;*.mp3;*.wma;*.aiff;*.aif|Todos os arquivos|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        bool? accepted;
        _showingDialog = true;
        try { accepted = dialog.ShowDialog(this); }
        finally { _showingDialog = false; }
        if (accepted != true) return;
        _benchmarkAudioPath = dialog.FileName;
        DeleteBenchmarkRecordingFile();
        BenchmarkAudioPathText.Text = Path.GetFileName(dialog.FileName);
        BenchmarkAudioPathText.ToolTip = dialog.FileName;
        BenchmarkResultText.Text = "Áudio selecionado. O trecho deve ter até 30 segundos.";
    }

    private void RecordBenchmarkAudio_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkRecorder is not null)
        {
            StopBenchmarkRecording();
            return;
        }
        if (_benchmarkRunning) return;

        try
        {
            if (_settings.VoiceWakeWordEnabled) StopVoiceWakeWord();
            var buffer = new MemoryStream();
            var recorder = new WaveInEvent
            {
                WaveFormat = new WaveFormat(16000, 16, 1),
                BufferMilliseconds = 100
            };
            recorder.DataAvailable += BenchmarkRecording_DataAvailable;
            recorder.RecordingStopped += BenchmarkRecording_Stopped;
            _benchmarkRecordingBuffer = buffer;
            _benchmarkRecorder = recorder;
            _benchmarkRecordingStartedAt = DateTimeOffset.Now;
            _benchmarkRecordingTimer.Start();
            RecordBenchmarkAudioButton.Content = "Parar gravação";
            SelectBenchmarkAudioButton.IsEnabled = false;
            RunBenchmarkButton.IsEnabled = false;
            BenchmarkAudioPathText.Text = "Gravando… 30 s restantes";
            BenchmarkResultText.Text = _settings.VoiceWakeWordEnabled
                ? "Gravação em andamento. A escuta de ativação Jey será retomada ao terminar."
                : "Gravação em andamento.";
            recorder.StartRecording();
        }
        catch (Exception exception)
        {
            CleanupBenchmarkRecorder();
            ResumeVoiceWakeWordAfterBenchmarkRecording();
            BenchmarkResultText.Text = $"Não foi possível iniciar a gravação: {exception.Message}";
        }
    }

    private void BenchmarkRecording_DataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        lock (_benchmarkRecordingLock)
            _benchmarkRecordingBuffer?.Write(e.Buffer, 0, e.BytesRecorded);
    }

    private void BenchmarkRecordingTimer_Tick(object? sender, EventArgs e)
    {
        var elapsed = DateTimeOffset.Now - _benchmarkRecordingStartedAt;
        var remainingSeconds = Math.Max(0, (int)Math.Ceiling(VoiceModelOptions.GemmaMaximumAudioDuration.TotalSeconds - elapsed.TotalSeconds));
        BenchmarkAudioPathText.Text = $"Gravando… {remainingSeconds} s restantes";
        if (remainingSeconds == 0) StopBenchmarkRecording();
    }

    private void StopBenchmarkRecording()
    {
        var recorder = _benchmarkRecorder;
        if (recorder is null) return;
        RecordBenchmarkAudioButton.IsEnabled = false;
        BenchmarkResultText.Text = "Finalizando gravação…";
        try { recorder.StopRecording(); }
        catch (Exception exception)
        {
            CleanupBenchmarkRecorder();
            ResumeVoiceWakeWordAfterBenchmarkRecording();
            BenchmarkResultText.Text = $"A gravação não pôde ser finalizada: {exception.Message}";
        }
    }

    private void BenchmarkRecording_Stopped(object? sender, StoppedEventArgs e)
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            byte[] pcm;
            lock (_benchmarkRecordingLock)
                pcm = _benchmarkRecordingBuffer?.ToArray() ?? [];
            CleanupBenchmarkRecorder();
            ResumeVoiceWakeWordAfterBenchmarkRecording();
            if (e.Exception is not null)
            {
                BenchmarkResultText.Text = $"A gravação falhou: {e.Exception.Message}";
                return;
            }
            if (pcm.Length < VoiceModelOptions.GemmaPcmBytesPerSecond / 2)
            {
                BenchmarkResultText.Text = "Gravação muito curta ou sem áudio. Tente novamente.";
                return;
            }

            try
            {
                DeleteBenchmarkRecordingFile();
                _benchmarkRecordedAudioPath = VoiceModelBenchmark.WriteTemporaryWave(pcm);
                _benchmarkAudioPath = _benchmarkRecordedAudioPath;
                BenchmarkAudioPathText.Text = $"Gravação pronta · {pcm.Length / (double)VoiceModelOptions.GemmaPcmBytesPerSecond:N1} s";
                BenchmarkAudioPathText.ToolTip = "Áudio gravado para este benchmark";
                BenchmarkResultText.Text = "Gravação pronta para comparar. Escolha o idioma e inicie o benchmark.";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                BenchmarkResultText.Text = $"Não foi possível salvar a gravação temporária: {exception.Message}";
            }
        }));

    private void CleanupBenchmarkRecorder()
    {
        _benchmarkRecordingTimer.Stop();
        if (_benchmarkRecorder is { } recorder)
        {
            recorder.DataAvailable -= BenchmarkRecording_DataAvailable;
            recorder.RecordingStopped -= BenchmarkRecording_Stopped;
            recorder.Dispose();
        }
        _benchmarkRecorder = null;
        lock (_benchmarkRecordingLock)
        {
            _benchmarkRecordingBuffer?.Dispose();
            _benchmarkRecordingBuffer = null;
        }
        RecordBenchmarkAudioButton.Content = "Gravar áudio · até 30 s";
        RecordBenchmarkAudioButton.IsEnabled = true;
        SelectBenchmarkAudioButton.IsEnabled = true;
        RunBenchmarkButton.IsEnabled = true;
    }

    private void ResumeVoiceWakeWordAfterBenchmarkRecording()
    {
        if (!_settings.VoiceWakeWordEnabled || _voiceWakeWord is not null || _closingForExit) return;
        try { StartVoiceWakeWord(); }
        catch (Exception exception) { SetStatus($"A gravação terminou, mas a escuta Jey não reiniciou: {exception.Message}", false); }
    }

    private void DeleteBenchmarkRecordingFile()
    {
        if (_benchmarkRecordedAudioPath is null) return;
        var directory = Path.GetDirectoryName(_benchmarkRecordedAudioPath);
        try { if (File.Exists(_benchmarkRecordedAudioPath)) File.Delete(_benchmarkRecordedAudioPath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        try { if (directory is not null && Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (_benchmarkAudioPath == _benchmarkRecordedAudioPath) _benchmarkAudioPath = null;
        _benchmarkRecordedAudioPath = null;
    }

    private async void RunVoiceBenchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkRecorder is not null) return;
        if (_benchmarkRunning) return;
        if (string.IsNullOrWhiteSpace(_benchmarkAudioPath) || !File.Exists(_benchmarkAudioPath))
        {
            BenchmarkResultText.Text = "Escolha primeiro um arquivo de áudio base.";
            return;
        }
        var language = (BenchmarkLanguageCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "pt";
        _benchmarkRunning = true;
        RunBenchmarkButton.IsEnabled = false;
        SelectBenchmarkAudioButton.IsEnabled = false;
        BenchmarkProgress.Visibility = Visibility.Visible;
        BenchmarkResultText.Text = "Preparando o áudio…";
        var progress = new Progress<string>(message => BenchmarkResultText.Text = message);
        try
        {
            var report = await new VoiceModelBenchmark().RunAsync(_benchmarkAudioPath, language, progress);
            BenchmarkResultText.Text = report;
        }
        catch (Exception exception)
        {
            BenchmarkResultText.Text = $"O benchmark não pôde ser concluído: {exception.Message}";
        }
        finally
        {
            _benchmarkRunning = false;
            BenchmarkProgress.Visibility = Visibility.Collapsed;
            RunBenchmarkButton.IsEnabled = true;
            SelectBenchmarkAudioButton.IsEnabled = true;
        }
    }

    private void RefreshMemoryStatus()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var appMib = process.WorkingSet64 / (1024d * 1024d);
            var externalBytes = TranscriptionMemoryStatus.HasActiveExternalModels
                ? TranscriptionMemoryStatus.CurrentExternalModelBytes
                : TranscriptionMemoryStatus.LastExternalModelPeakBytes;
            var label = TranscriptionMemoryStatus.HasActiveExternalModels ? "agora" : "pico externo";
            FooterMemoryText.Text = $"RAM JMD+Vosk {appMib:N0} MiB · {label} {externalBytes / (1024d * 1024d):N0} MiB";
        }
        catch (InvalidOperationException)
        {
            FooterMemoryText.Text = "RAM indisponível";
        }
    }

    private void JeyMenuItem_Click(object sender, RoutedEventArgs e)
    {
        _navigation.ShowJeySettings();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Visible;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Visible;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "Jey";
        PageSubtitle.Text = "Opções para comandos de voz";
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        ShowAboutPage();
    }

    private JmdroidApiServer EnsureJmdroidApiServer()
    {
        var taskApi = _todoTaskApiService;
        if (taskApi is null)
        {
            taskApi = new TodoTaskApiService(_todoTaskStore,
                _historyStore ?? throw new InvalidOperationException("O histórico ainda não está disponível."));
            taskApi.TasksChanged += RefreshTodoTasksFromApi;
            _todoTaskApiService = taskApi;
        }
        if (_jmdroidApiServer is null)
        {
            var hadDesktopIdentity = !string.IsNullOrWhiteSpace(_settings.DesktopIdentityPublicKey) && !string.IsNullOrWhiteSpace(_settings.ProtectedDesktopIdentityPrivateKey);
            DesktopPeerIdentity.Ensure(_settings);
            if (!hadDesktopIdentity) _settingsStore.Save(_settings);
            _jmdroidApiServer = new JmdroidApiServer(
                GetJmdroidApiCommands,
                ExecuteJmdroidCommandAsync,
                _settings.JmdroidDevices,
                _settings,
                () => _settingsStore.Save(_settings),
                taskApi,
                () => string.IsNullOrWhiteSpace(_settings.Businessmap.TaskAttachmentsFolder)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", "TaskAttachments")
                    : _settings.Businessmap.TaskAttachmentsFolder)
            {
                ScreenShareMaxFps = _settings.JmdroidScreenShareMaxFps
            };
            _jmdroidApiServer.ScreenShareRequested += ShowAndroidScreenShareWindow;
            _jmdroidApiServer.ScreenShareFrameReceived += UpdateAndroidScreenShareFrame;
            _jmdroidApiServer.ScreenShareStatusChanged += UpdateAndroidScreenShareStatus;
            _jmdroidApiServer.ScreenShareEnded += UpdateAndroidScreenShareStatus;
            _jmdroidApiServer.DesktopScreenShareReady += StartDesktopScreenCapture;
            _jmdroidApiServer.DesktopScreenShareEnded += StopDesktopScreenCapture;
            _jmdroidApiServer.PairingRequestsChanged += ShowNextJmdroidPairingRequest;
        }
        return _jmdroidApiServer;
    }

    private void ShowNextJmdroidPairingRequest()
    {
        _ = Dispatcher.BeginInvoke(new Action(ShowNextJmdroidPairingRequestOnUiThread));
    }

    private void ShowNextJmdroidPairingRequestOnUiThread()
    {
        var server = _jmdroidApiServer;
        if (server is null) return;
        var requests = server.GetPendingRequests()
            .Where(request => request.IdentityPeerId is not null)
            .OrderBy(request => request.CreatedAt)
            .ToArray();
        var pendingIds = requests.Select(request => request.Id).ToHashSet(StringComparer.Ordinal);
        _dismissedJmdroidPairingRequests.RemoveWhere(requestId => !pendingIds.Contains(requestId));

        foreach (var active in _jmdroidPairingNotifications.ToArray())
            if (!pendingIds.Contains(active.Key)) active.Value.Close();
        if (_jmdroidPairingNotifications.Count > 0) return;

        var request = requests.FirstOrDefault(candidate => !_dismissedJmdroidPairingRequests.Contains(candidate.Id));
        if (request is null) return;
        var displayDuration = request.CreatedAt.AddMinutes(5) - DateTimeOffset.UtcNow;
        if (displayDuration <= TimeSpan.Zero) return;

        var identity = request.IdentityPeerId!;
        var message = $"{request.DeviceName} · JMDroid {request.AppVersion}\nIdentidade: {identity[..Math.Min(identity.Length, 16)]}\nAprovar o acesso deste celular ao JMD?";
        var notification = new JmdNotificationWindow(message, historyId: null, displayDuration: displayDuration,
            resolvePairing: approve => approve
                ? server.ApprovePairing(request.Id)
                : server.DenyPairing(request.Id));
        _jmdroidPairingNotifications[request.Id] = notification;
        notification.Closed += (_, _) =>
        {
            _jmdroidPairingNotifications.Remove(request.Id);
            if (server.GetPendingRequests().Any(pending => pending.Id == request.Id))
                _dismissedJmdroidPairingRequests.Add(request.Id);
            ShowNextJmdroidPairingRequest();
        };
        PrepareWindowForCaptureExclusion(notification);
        notification.Show();
    }

    private void ShowAndroidScreenShareWindow(string deviceId, string deviceName, string shareId)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ShowAndroidScreenShareWindow(deviceId, deviceName, shareId)));
            return;
        }
        if (!_androidScreenShareWindows.TryGetValue(deviceId, out var window))
        {
            window = new AndroidScreenShareWindow(deviceId, deviceName, shareId);
            _androidScreenShareWindows[deviceId] = window;
            window.InputRequested += (activeShareId, input) =>
                _ = SendAndroidScreenShareInputAsync(deviceId, window, activeShareId, input);
            window.TextRequested += (activeShareId, text) =>
                _ = SendAndroidScreenShareTextAsync(deviceId, window, activeShareId, text);
            window.ClosedByUser += () =>
            {
                if (_androidScreenShareWindows.TryGetValue(deviceId, out var current) && ReferenceEquals(current, window))
                {
                    _androidScreenShareWindows.Remove(deviceId);
                    _ = _jmdroidApiServer?.StopScreenShareAsync(deviceId);
                }
            };
            window.Show();
        }
        else if (!window.IsVisible)
            window.Show();
        window.SetShareId(shareId);
        window.PrepareForShare();
        window.Activate();
    }

    private async Task SendAndroidScreenShareInputAsync(string deviceId, AndroidScreenShareWindow window, string shareId, ScreenShareInputRequest input)
    {
        var server = _jmdroidApiServer;
        if (server is null) return;
        var sent = await server.SendScreenShareInputAsync(deviceId, shareId, input.Action, input.X, input.Y,
            input.DeltaX, input.DeltaY, input.FrameWidth, input.FrameHeight, input.EndX, input.EndY, input.DurationMilliseconds);
        if (!sent && window.IsVisible && window.ShareId == shareId)
            window.SetTransientStatus("O celular não recebeu o gesto. Confirme se a transmissão continua ativa e se o Android implementa controle remoto.");
    }

    private async Task SendAndroidScreenShareTextAsync(string deviceId, AndroidScreenShareWindow window, string shareId, string text)
    {
        var server = _jmdroidApiServer;
        if (server is null) return;
        var sent = await server.SendScreenShareTextAsync(deviceId, shareId, text);
        if (!sent && window.IsVisible && window.ShareId == shareId)
            window.SetTransientStatus("O celular não recebeu o texto. Confirme se a transmissão continua ativa.");
    }

    private void UpdateAndroidScreenShareFrame(string deviceId, ReadOnlyMemory<byte> frame)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => UpdateAndroidScreenShareFrame(deviceId, frame)));
            return;
        }
        if (_androidScreenShareWindows.TryGetValue(deviceId, out var window)) window.ShowFrame(frame);
    }

    private void UpdateAndroidScreenShareStatus(string deviceId, string status)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => UpdateAndroidScreenShareStatus(deviceId, status)));
            return;
        }
        if (_androidScreenShareWindows.TryGetValue(deviceId, out var window)) window.SetTransientStatus(status);
    }

    public async Task StartJmdroidApiForNetworkDiscoveryAsync()
    {
        _jmdroidApiRetryTimer.Start();
        try
        {
            await EnsureJmdroidApiServer().StartForNetworkDiscoveryAsync(_settings.JmdroidUseHttp);
            _lastJmdroidApiStartError = null;
        }
        catch (Exception exception)
        {
            if (!string.Equals(_lastJmdroidApiStartError, exception.Message, StringComparison.Ordinal))
            {
                CriticalErrorLog.Write("Iniciar API JMD para descoberta na rede", exception);
                _lastJmdroidApiStartError = exception.Message;
            }
        }
    }

    private Task RetryJmdroidApiForNetworkDiscoveryAsync()
    {
        if (_jmdroidApiServer is { IsRunning: true, ListeningAddress: { } address } server &&
            server.AvailableNetworkAddresses.Any(candidate => candidate.Address.Equals(address)))
            return Task.CompletedTask;
        return StartJmdroidApiForNetworkDiscoveryAsync();
    }

    private async void DesktopNetworkMenuItem_Click(object sender, RoutedEventArgs e)
    {
        await StartJmdroidApiForNetworkDiscoveryAsync();
        _desktopConnectionsPanel ??= new DesktopConnectionsPanel(EnsureJmdroidApiServer(), _settings, _settingsStore);
        AndroidSettingsHost.Content = _desktopConnectionsPanel;
        _navigation.ShowShortcutSettings();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Visible;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "JMD na rede";
        PageSubtitle.Text = "Descubra outros computadores JMD na rede privada";
        PauseConfiguredShortcuts();
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void AndroidMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var server = EnsureJmdroidApiServer();
        _androidSettingsPanel ??= new AndroidSettingsPanel(server, _settings.JmdroidUseHttp, _settings.JmdroidScreenShareMaxFps, SaveJmdroidTransportPreference, SaveJmdroidScreenShareFpsPreference);
        AndroidSettingsHost.Content = _androidSettingsPanel;
        _navigation.ShowShortcutSettings();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Visible;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "JMDroid para Android";
        PageSubtitle.Text = "Instale o app ou conecte seus aparelhos";
        PauseConfiguredShortcuts();
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void RefreshTodoTasksFromApi()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshTodoTasksFromApi);
            return;
        }
        _todoTasks.Clear();
        foreach (var task in _todoTaskStore.GetAll()) _todoTasks.Add(FromTodoTaskEntry(task));
        _todoTaskPanel?.Refresh();
        if (HistoryPage.Visibility == Visibility.Visible) RefreshHistory();
    }

    private string? SaveJmdroidTransportPreference(bool useHttp)
    {
        var previous = _settings.JmdroidUseHttp;
        _settings.JmdroidUseHttp = useHttp;
        try
        {
            _settingsStore.Save(_settings);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.JmdroidUseHttp = previous;
            CriticalErrorLog.Write("Salvar preferência HTTP do JMDroid", exception);
            return exception.Message;
        }
    }

    private string? SaveJmdroidScreenShareFpsPreference(int framesPerSecond)
    {
        var previous = _settings.JmdroidScreenShareMaxFps;
        _settings.JmdroidScreenShareMaxFps = JmdroidScreenSharePolicy.NormalizeFramesPerSecond(framesPerSecond);
        try
        {
            _settingsStore.Save(_settings);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _settings.JmdroidScreenShareMaxFps = previous;
            CriticalErrorLog.Write("Salvar limite de FPS da transmissão JMDroid", exception);
            return exception.Message;
        }
    }

    private IReadOnlyList<JmdroidApiCommand> GetJmdroidApiCommands()
    {
        if (!Dispatcher.CheckAccess()) return Dispatcher.Invoke(GetJmdroidApiCommands);
        var commands = _commands.Select(command =>
        {
            var searchTerms = command.Id is "screenShare" or "desktopScreenShare"
                ? command.Id == "screenShare"
                    ? new[] { "compartilhar tela", "espelhar tela", "streaming", "screen share" }
                    : new[] { "compartilhar desktop", "tela do computador", "ver computador no celular", "desktop screen share" }
                : command.VoicePhrasesDisplay
                    .Replace("Jey:", string.Empty, StringComparison.CurrentCultureIgnoreCase)
                    .Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var enabled = !_settings.DisabledCommands.Contains(command.Id);
            var custom = _settings.CustomShortcuts.FirstOrDefault(item => item.Id == command.Id);
            var available = enabled && (JmdroidRemoteCommandPolicy.IsRemoteCommand(command.Id) || custom?.AllowJmdroidExecution == true);
            var reason = !enabled ? "Este comando está desativado nas configurações do JMD."
                : available ? null : custom is not null
                    ? "A execução pelo JMDroid está bloqueada. Desmarque ‘Bloquear execução pelo JMDroid (Android)’ ao editar este workflow."
                    : "Este comando depende de interação com o computador e não pode ser executado remotamente.";
            var variables = custom is null ? [] : custom.Steps
                .SelectMany(step => Regex.Matches(step.Value, "\\{\\{([A-Za-z][A-Za-z0-9_]{0,39})\\}\\}")
                    .Select(match => match.Groups[1].Value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            object? inputSchema = JmdroidRemoteCommandPolicy.RequiresEmptyInput(command.Id) ? new
            {
                type = "object",
                properties = new { },
                additionalProperties = false
            } : custom is null ? null : new
            {
                type = "object",
                properties = new
                {
                    variables = new
                    {
                        type = "object",
                        additionalProperties = false,
                        properties = variables.ToDictionary(name => name, _ => (object)new { type = "string", maxLength = 10000 })
                    }
                }
            };
            return new JmdroidApiCommand(command.Id, command.Name, command.Description, command.Shortcut,
                available, reason, searchTerms, custom is not null, inputSchema, custom?.IconDataUrl,
                custom is not null && _settings.VoicePhrases.TryGetValue(custom.Id, out var phrases) ? phrases.ToArray() : []);
        }).ToList();
        return commands;
    }

    private async Task StartAndroidScreenShareFromDesktopAsync()
    {
        var server = EnsureJmdroidApiServer();
        var connectedDevices = server.PairedDevices.Where(device => server.IsDeviceConnected(device.Id)).ToArray();
        if (connectedDevices.Length == 0)
        {
            Notify("JMDroid", "Nenhum celular pareado está conectado. Abra o app no Android e tente novamente.", false);
            return;
        }

        JmdroidPairedDevice? selectedDevice = connectedDevices[0];
        if (connectedDevices.Length > 1)
        {
            var picker = new AndroidScreenShareDevicePickerWindow(connectedDevices);
            if (picker.ShowDialog() != true) return;
            selectedDevice = picker.SelectedDevice;
        }
        if (selectedDevice is null) return;

        var result = await server.StartScreenShareAsync(selectedDevice);
        if (result.Status == "succeeded")
            Notify("JMDroid", $"{result.Text} Confirme a solicitação no Android.", true);
        else
            Notify("JMDroid", result.Error ?? "Não foi possível iniciar o compartilhamento.", false);
    }

    private async Task ToggleDesktopScreenShareFromDesktopAsync()
    {
        var server = EnsureJmdroidApiServer();
        var connectedDevices = server.PairedDevices.Where(device => server.IsDeviceConnected(device.Id)).ToArray();
        if (connectedDevices.Length == 0)
        {
            Notify("JMDroid", "Nenhum celular pareado está conectado. Abra o app no Android e tente novamente.", false);
            return;
        }

        JmdroidPairedDevice? selectedDevice = connectedDevices[0];
        if (connectedDevices.Length > 1)
        {
            var picker = new AndroidScreenShareDevicePickerWindow(connectedDevices);
            if (picker.ShowDialog() != true) return;
            selectedDevice = picker.SelectedDevice;
        }
        if (selectedDevice is null) return;

        if (server.IsDesktopScreenShareActive(selectedDevice.Id))
        {
            await server.StopDesktopScreenShareAsync(selectedDevice.Id);
            Notify("JMDroid", $"Visualização da tela do computador encerrada em {selectedDevice.Name}.", true);
            return;
        }

        var result = await server.StartDesktopScreenShareAsync(selectedDevice);
        if (result.Status == "succeeded") Notify("JMDroid", result.Text ?? "Pedido enviado ao celular.", true);
        else Notify("JMDroid", result.Error ?? "Não foi possível iniciar o compartilhamento.", false);
    }

    private void StartDesktopScreenCapture(string deviceId, string deviceName, string shareId, int width, int height, int framesPerSecond)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => StartDesktopScreenCapture(deviceId, deviceName, shareId, width, height, framesPerSecond)));
            return;
        }

        if (_desktopScreenCaptures.TryGetValue(deviceId, out var previous)) previous.Cancellation.Cancel();
        var cancellation = new CancellationTokenSource();
        _desktopScreenCaptures[deviceId] = (shareId, cancellation);
        _ = StreamDesktopScreenCaptureAsync(deviceId, deviceName, shareId, width, height, framesPerSecond, cancellation);
    }

    private async Task StreamDesktopScreenCaptureAsync(
        string deviceId, string deviceName, string shareId, int width, int height, int framesPerSecond,
        CancellationTokenSource cancellation)
    {
        try
        {
            var server = _jmdroidApiServer;
            if (server is null) return;
            await DesktopScreenCaptureStreamer.StreamAsync(width, height, framesPerSecond,
                () => server.GetDesktopScreenShareViewport(deviceId, shareId),
                (frame, token) => server.SendDesktopScreenShareFrameAsync(deviceId, shareId, frame, token), cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (_jmdroidApiServer is { } server)
                await server.FailDesktopScreenShareAsync(deviceId, shareId,
                    $"Falha ao capturar a tela do computador: {exception.GetBaseException().Message}");
            CriticalErrorLog.Write($"Transmitir tela do computador para {deviceName}", exception);
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_desktopScreenCaptures.TryGetValue(deviceId, out var current) && ReferenceEquals(current.Cancellation, cancellation))
                    _desktopScreenCaptures.Remove(deviceId);
            });
            cancellation.Dispose();
        }
    }

    private void StopDesktopScreenCapture(string deviceId, string status)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => StopDesktopScreenCapture(deviceId, status)));
            return;
        }
        if (_desktopScreenCaptures.TryGetValue(deviceId, out var current)) current.Cancellation.Cancel();
    }

    private async Task<JmdroidExecutionResult> ExecuteJmdroidCommandAsync(
        string commandId, JsonElement input, CancellationToken cancellationToken)
    {
        var custom = _settings.CustomShortcuts.FirstOrDefault(item => item.Id == commandId);
        if (custom is not null)
        {
            if (!_settings.CustomShortcuts.Any(item => item.Id == commandId && item.AllowJmdroidExecution))
                return new JmdroidExecutionResult("failed", Error: "A execução remota deste comando está desativada. Habilite-a ao editar o comando no JMD.");
            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("variables", out var suppliedVariables))
            {
                if (suppliedVariables.ValueKind != JsonValueKind.Object)
                    return new JmdroidExecutionResult("failed", Error: "O campo variables precisa ser um objeto de textos.");
                foreach (var property in suppliedVariables.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() is not { Length: <= 10000 } value)
                        return new JmdroidExecutionResult("failed", Error: "Cada variável deve ser um texto com até 10.000 caracteres.");
                    variables[property.Name] = value;
                }
            }
            var referencedVariables = custom.Steps.SelectMany(step => Regex.Matches(step.Value, "\\{\\{([A-Za-z][A-Za-z0-9_]{0,39})\\}\\}")
                    .Select(match => match.Groups[1].Value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (variables.Keys.Any(name => !referencedVariables.Contains(name)))
                return new JmdroidExecutionResult("failed", Error: "Foi informada uma variável que não é usada por este comando.");
            try
            {
                var succeeded = await Dispatcher.InvokeAsync(() => RunCustomWorkflowAsync(custom, dynamicVariables: variables)).Task.Unwrap();
                return succeeded
                    ? new JmdroidExecutionResult("succeeded", $"Workflow concluído: {custom.Name}.")
                    : new JmdroidExecutionResult("failed", Error: $"O workflow {custom.Name} falhou. Consulte o Histórico do JMD.");
            }
            catch (OperationCanceledException)
            {
                return new JmdroidExecutionResult("failed", Error: "A execução foi cancelada.");
            }
        }
        if (JmdroidRemoteCommandPolicy.RequiresEmptyInput(commandId))
        {
            try
            {
                return await Dispatcher.InvokeAsync(async () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (_settings.DisabledCommands.Contains(commandId))
                        return new JmdroidExecutionResult("failed", Error: "Este comando está desativado nas configurações do JMD.");
                    switch (commandId)
                    {
                        case "todoCreate":
                            return await CreateTodoTaskAsync(captureForegroundSelection: false)
                                ? new JmdroidExecutionResult("succeeded", "Janela de criação de tarefa concluída.")
                                : new JmdroidExecutionResult("failed", Error: "A criação da tarefa foi cancelada no computador.");
                        case "todoPanel":
                            ShowTodoTaskPanel();
                            return new JmdroidExecutionResult("succeeded", "Painel de tarefas aberto no computador.");
                        case "todoPanelClose":
                            _todoTaskPanel?.Hide();
                            return new JmdroidExecutionResult("succeeded", "Painel de tarefas fechado no computador.");
                        case "about":
                            ShowAboutPage();
                            return new JmdroidExecutionResult("succeeded", "Tela Sobre aberta no computador.");
                        case "hibernate":
                        case "suspend":
                        case "lock":
                            return ExecuteSystemPowerCommand(commandId)
                                ? new JmdroidExecutionResult("succeeded", "Comando de energia enviado ao computador.")
                                : new JmdroidExecutionResult("failed", Error: "Não foi possível executar o comando de energia.");
                        default:
                            return new JmdroidExecutionResult("failed", Error: "Este comando não está disponível para execução remota.");
                    }
                }).Task.Unwrap();
            }
            catch (OperationCanceledException)
            {
                return new JmdroidExecutionResult("failed", Error: "A execução foi cancelada.");
            }
        }
        var text = input.TryGetProperty("text", out var textElement) && textElement.ValueKind == JsonValueKind.String
            ? textElement.GetString()
            : null;
        if (string.IsNullOrEmpty(text) || text.Length > 1_000_000)
            return new JmdroidExecutionResult("failed", Error: "Informe o campo text com até 1.000.000 de caracteres.");

        return await Dispatcher.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_settings.DisabledCommands.Contains(commandId))
                return new JmdroidExecutionResult("failed", Error: "Este comando está desativado nas configurações do JMD.");

            string? output;
            string? error = null;
            int? inputCount = null;
            int? outputCount = null;
            if (commandId == "clipboard")
            {
                var result = _transformation.Transform(text, _settings.PreferredDelimiter);
                output = result.Value;
                error = result.Error;
                inputCount = result.InputItemCount;
                outputCount = result.OutputItemCount;
            }
            else if (commandId is "upperCase" or "lowerCase" or "titleCase")
            {
                output = commandId switch
                {
                    "upperCase" => TextCaseTransform.Upper(text),
                    "lowerCase" => TextCaseTransform.Lower(text),
                    _ => TextCaseTransform.Title(text)
                };
            }
            else if (commandId is "jsonPretty" or "jsonCompact")
            {
                var result = _structuredDataFormatter.Transform(text,
                    commandId == "jsonPretty" ? StructuredDataLayout.Pretty : StructuredDataLayout.Compact).Transformation;
                output = result.Value;
                error = result.Error;
            }
            else
            {
                return new JmdroidExecutionResult("failed", Error: "Este comando não está disponível para execução remota.");
            }

            if (output is null)
                return new JmdroidExecutionResult("failed", Error: error ?? "Não foi possível executar o comando.");
            RecordActionHistory($"Executar pelo JMDroid: {commandId}", text, output);
            return new JmdroidExecutionResult("succeeded", output, InputItemCount: inputCount, OutputItemCount: outputCount);
        }).Task;
    }

    private void AdvancedSettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        SettingsTabs.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        AndroidSettingsPage.Visibility = Visibility.Collapsed;
        WorkflowSettingsPage.Visibility = Visibility.Collapsed;
        SqlInTestPage.Visibility = Visibility.Collapsed;
        SnippetManagementPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        AdvancedSettingsPage.Visibility = Visibility.Visible;
        AboutPage.Visibility = Visibility.Collapsed;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Visible;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "Configurações avançadas";
        UpdateBrowserPluginStatus();
        PageSubtitle.Text = "Ajustes de comportamento do JMD";
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void OpenCriticalLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CriticalErrorLog.EnsureExists();
            Process.Start(new ProcessStartInfo(CriticalErrorLog.FilePath) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            CriticalErrorLog.Write("Ao abrir o log de falhas críticas", exception);
            SetStatus($"Não foi possível abrir o log de falhas: {exception.Message}", false, exception.ToString());
        }
    }

    private void UpdateBrowserPluginStatus()
    {
        var chrome = BrowserPluginSetup.IsInstalled(SupportedBrowser.Chrome);
        var edge = BrowserPluginSetup.IsInstalled(SupportedBrowser.Edge);
        var chromeConnected = chrome && BrowserPluginSetup.IsConnectedRecently(SupportedBrowser.Chrome);
        var edgeConnected = edge && BrowserPluginSetup.IsConnectedRecently(SupportedBrowser.Edge);
        BrowserPluginStatusText.Text = $"Chrome: {(chromeConnected ? "conectado" : chrome ? "host configurado" : "não configurado")} · " +
            $"Edge: {(edgeConnected ? "conectado" : edge ? "host configurado" : "não configurado")}. Use Configurar para ver as etapas.";
    }

    private void ConfigureChromePlugin_Click(object sender, RoutedEventArgs e) => ConfigureBrowserPlugin(SupportedBrowser.Chrome);
    private void ConfigureEdgePlugin_Click(object sender, RoutedEventArgs e) => ConfigureBrowserPlugin(SupportedBrowser.Edge);

    private void ConfigureBrowserPlugin(SupportedBrowser browser)
    {
        try
        {
            BrowserPluginSetup.Install(browser);
            UpdateBrowserPluginStatus();
            var assistant = new BrowserPluginSetupWindow(browser) { Owner = this };
            assistant.ShowDialog();
            UpdateBrowserPluginStatus();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            BrowserPluginStatusText.Text = $"Falha ao configurar o plugin: {exception.Message}";
            SetStatus($"Falha ao configurar o plugin de navegador: {exception.Message}", false, exception.ToString());
        }
    }

    private void RemoveBrowserPlugin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            BrowserPluginSetup.Uninstall(SupportedBrowser.Chrome);
            BrowserPluginSetup.Uninstall(SupportedBrowser.Edge);
            UpdateBrowserPluginStatus();
            BrowserPluginStatusText.Text = "Integração local removida de Chrome e Edge. Se carregada, remova a extensão na página de extensões.";
            SetStatus("Integração local removida de Chrome e Edge.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            BrowserPluginStatusText.Text = $"Falha ao remover a integração: {exception.Message}";
            SetStatus($"Falha ao remover a integração: {exception.Message}", false, exception.ToString());
        }
    }

    private void OpenBrowserPluginFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{BrowserPluginSetup.ExtensionDirectory}\"") { UseShellExecute = true }); }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        { BrowserPluginStatusText.Text = $"Não foi possível abrir a pasta: {exception.Message}"; SetStatus($"Não foi possível abrir a pasta do plugin: {exception.Message}", false, exception.ToString()); }
    }

    private string AppDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD");

    private void InitializeBackupSettings()
    {
        _loadingBackupSettings = true;
        AutomaticBackupsToggle.IsChecked = _settings.AutomaticBackupsEnabled;
        BackupDirectoryTextBox.Text = string.IsNullOrWhiteSpace(_settings.BackupDirectory)
            ? JmdBackupService.DefaultBackupDirectory(AppDataDirectory) : _settings.BackupDirectory;
        BackupFrequencyCombo.SelectedItem = BackupFrequencyCombo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => int.TryParse(item.Tag as string, out var days) && days == _settings.BackupIntervalDays)
            ?? BackupFrequencyCombo.Items.OfType<ComboBoxItem>().First();
        BackupRetentionCombo.SelectedItem = BackupRetentionCombo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => int.TryParse(item.Tag as string, out var count) && count == _settings.BackupRetentionCount)
            ?? BackupRetentionCombo.Items.OfType<ComboBoxItem>().First(item => item.Tag as string == "10");
        UpdateBackupStatusText();
        _loadingBackupSettings = false;
    }

    private void UpdateBackupStatusText()
    {
        BackupStatusText.Text = _settings.LastBackupAtUtc is { } lastBackup
            ? $"Último backup: {lastBackup.ToLocalTime():g}"
            : "Nenhum backup realizado ainda.";
        if (!_settings.AutomaticBackupsEnabled) BackupStatusText.Text += " · Backup automático desativado.";
    }

    private void BackupSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loadingBackupSettings) SaveBackupSettings();
    }

    private void BackupFrequency_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingBackupSettings) SaveBackupSettings();
    }

    private void BackupSettings_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_loadingBackupSettings) SaveBackupSettings();
    }

    private void SaveBackupSettings()
    {
        _settings.AutomaticBackupsEnabled = AutomaticBackupsToggle.IsChecked == true;
        _settings.BackupDirectory = BackupDirectoryTextBox.Text.Trim();
        if (BackupFrequencyCombo.SelectedItem is ComboBoxItem { Tag: string frequency } && int.TryParse(frequency, out var days))
            _settings.BackupIntervalDays = days;
        if (BackupRetentionCombo.SelectedItem is ComboBoxItem { Tag: string retention } && int.TryParse(retention, out var count))
            _settings.BackupRetentionCount = count;
        try
        {
            _settingsStore.Save(_settings);
            UpdateBackupStatusText();
            SetStatus("Preferências de backup salvas.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar as preferências de backup: {exception.Message}", false);
        }
    }

    private void ChooseBackupDirectory_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Escolha onde o JMD deve guardar os backups",
            SelectedPath = BackupDirectoryTextBox.Text,
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        BackupDirectoryTextBox.Text = dialog.SelectedPath;
        SaveBackupSettings();
    }

    private async void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        await RunBackupAsync(updateSchedule: true);
    }

    private async void BackupScheduleTimer_Tick(object? sender, EventArgs e)
    {
        if (!_settings.AutomaticBackupsEnabled || _backupRunning) return;
        var interval = TimeSpan.FromDays(Math.Clamp(_settings.BackupIntervalDays, 1, 30));
        if (_settings.LastBackupAtUtc is { } lastBackup && DateTimeOffset.UtcNow - lastBackup < interval) return;
        await RunBackupAsync(updateSchedule: true);
    }

    private async Task<string?> RunBackupAsync(bool updateSchedule)
    {
        if (_backupRunning) return null;
        _backupRunning = true;
        var previousBackupTime = _settings.LastBackupAtUtc;
        var backupTime = DateTimeOffset.UtcNow;
        if (updateSchedule)
        {
            _settings.LastBackupAtUtc = backupTime;
            try { _settingsStore.Save(_settings); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _settings.LastBackupAtUtc = previousBackupTime;
                _backupRunning = false;
                SetStatus($"Não foi possível atualizar o estado do backup: {exception.Message}", false);
                return null;
            }
        }
        try
        {
            var directory = string.IsNullOrWhiteSpace(_settings.BackupDirectory)
                ? JmdBackupService.DefaultBackupDirectory(AppDataDirectory) : _settings.BackupDirectory;
            var path = await Task.Run(() => JmdBackupService.CreateBackup(AppDataDirectory, directory,
                _settings.BackupRetentionCount, _settingsStore));
            UpdateBackupStatusText();
            BackupStatusText.Text += $" · {Path.GetFileName(path)}";
            SetStatus($"Backup criado: {path}", true);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException or JsonException)
        {
            if (updateSchedule)
            {
                _settings.LastBackupAtUtc = previousBackupTime;
                try { _settingsStore.Save(_settings); } catch (IOException) { }
            }
            UpdateBackupStatusText();
            SetStatus($"Não foi possível criar o backup: {exception.Message}", false);
            return null;
        }
        finally { _backupRunning = false; }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_backupRunning) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Selecione um backup do JMD",
            Filter = "Backup do JMD (*.jmdbackup)|*.jmdbackup|Todos os arquivos (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var choice = MessageBox.Show(this,
            "Sim: substituir as configurações, histórico, tarefas e anexos atuais pelo backup.\n\n" +
            "Não: mesclar comandos, histórico e tarefas. Em conflitos, os dados atuais são mantidos.\n\n" +
            "Cancelar: não fazer nada. Uma cópia de segurança do estado atual será criada antes da restauração.",
            "Restaurar ou mesclar backup", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (choice == MessageBoxResult.Cancel) return;
        var mode = choice == MessageBoxResult.Yes ? BackupRestoreMode.Replace : BackupRestoreMode.Merge;
        if (mode == BackupRestoreMode.Replace && MessageBox.Show(this,
                "Confirmar substituição? O JMD criará um backup de segurança antes de alterar os dados.",
                "Confirmar restauração", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        _backupRunning = true;
        string? safetyBackup = null;
        try
        {
            _settingsStore.Save(_settings);
            var backupDirectory = string.IsNullOrWhiteSpace(_settings.BackupDirectory)
                ? JmdBackupService.DefaultBackupDirectory(AppDataDirectory) : _settings.BackupDirectory;
            safetyBackup = await Task.Run(() => JmdBackupService.CreateBackup(AppDataDirectory, backupDirectory,
                _settings.BackupRetentionCount, _settingsStore, dialog.FileName));
            var result = JmdBackupService.Restore(dialog.FileName, AppDataDirectory, _settingsStore,
                _settings, _todoTaskStore, _historyStore ?? throw new InvalidOperationException("O histórico não está inicializado."), mode);
            var summary = mode == BackupRestoreMode.Replace
                ? "Os dados foram substituídos pelo backup."
                : $"Mesclagem concluída. Novas tarefas: {result.AddedTasks}; entradas de histórico: {result.AddedHistoryEntries}; configurações de comandos: {result.AddedCommandSettings}.";
            MessageBox.Show(this, $"{summary}\n\nO JMD será reiniciado para carregar os dados restaurados.",
                "Backup restaurado", MessageBoxButton.OK, MessageBoxImage.Information);
            RestartAfterBackupRestore();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException or JsonException or InvalidOperationException)
        {
            var safetyMessage = safetyBackup is null ? string.Empty : $"\n\nBackup de segurança: {safetyBackup}";
            MessageBox.Show(this, $"Não foi possível concluir a restauração: {exception.Message}{safetyMessage}",
                "Falha ao restaurar backup", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _backupRunning = false; }
    }

    private void RestartAfterBackupRestore()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Não foi possível localizar o executável do JMD para reiniciar.");
        var arguments = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? $" -ArgumentList '{Assembly.GetExecutingAssembly().Location.Replace("'", "''", StringComparison.Ordinal)}'" : string.Empty;
        var script = $"Start-Sleep -Seconds 2; Start-Process -FilePath '{executable.Replace("'", "''", StringComparison.Ordinal)}'{arguments}";
        var encodedScript = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        Process.Start(new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-EncodedCommand", encodedScript }
        });
        PrepareForExit();
        System.Windows.Application.Current.Shutdown();
    }

    private void AdvancedNotificationsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingAdvancedNotificationToggle) return;
        _settings.UseJmdNotifications = AdvancedNotificationsToggle.IsChecked == true;
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(_settings.UseJmdNotifications
                ? "Notificações próprias do JMD ativadas."
                : "Notificações padrão do Windows ativadas.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar a preferência de notificação: {exception.Message}", false);
        }
    }

    private void StartWithWindowsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingStartWithWindowsToggle) return;
        var enabled = StartWithWindowsToggle.IsChecked == true;
        var previousValue = _settings.StartWithWindows;
        try
        {
            WindowsStartupRegistration.SetEnabled(enabled);
            _settings.StartWithWindows = enabled;
            _settingsStore.Save(_settings);
            SetStatus(enabled ? "O JMD iniciará junto com o Windows." : "Inicialização do JMD com o Windows desativada.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            _settings.StartWithWindows = previousValue;
            _loadingStartWithWindowsToggle = true;
            StartWithWindowsToggle.IsChecked = previousValue;
            _loadingStartWithWindowsToggle = false;
            SetStatus($"Não foi possível alterar a inicialização do JMD: {exception.Message}", false);
        }
    }

    private void ApplicationUsageTrackingToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingApplicationUsageToggle) return;
        var enabled = ApplicationUsageTrackingToggle.IsChecked == true;
        var previousValue = _settings.ApplicationUsageTrackingEnabled;
        try
        {
            if (enabled) StartApplicationUsageTracking();
            else StopApplicationUsageTracking();
            _settings.ApplicationUsageTrackingEnabled = enabled;
            _settingsStore.Save(_settings);
            SetStatus(enabled ? "Monitoramento de uso de aplicativos ativado." : "Monitoramento de uso de aplicativos desativado.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            try
            {
                if (previousValue) StartApplicationUsageTracking();
                else StopApplicationUsageTracking();
            }
            catch (Exception recoveryException) when (recoveryException is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException) { }
            _settings.ApplicationUsageTrackingEnabled = previousValue;
            _loadingApplicationUsageToggle = true;
            ApplicationUsageTrackingToggle.IsChecked = previousValue;
            _loadingApplicationUsageToggle = false;
            SetStatus($"Não foi possível alterar o monitoramento de uso: {exception.Message}", false);
        }
    }

    private void ApplicationUsageReportButton_Click(object sender, RoutedEventArgs e) => ShowApplicationUsageReport();

    private void StartApplicationUsageTracking()
    {
        _applicationUsageStore ??= new ApplicationUsageStore(_applicationUsageDatabasePath
            ?? throw new InvalidOperationException("O caminho do banco de atividade não foi inicializado."));
        _applicationUsageTracker ??= new ApplicationUsageTracker(_applicationUsageStore);
        _applicationUsageTracker.Start();
        _applicationAudioUsageTracker ??= new ApplicationAudioUsageTracker(_applicationUsageStore);
        _applicationAudioUsageTracker.Start();
    }

    private void StopApplicationUsageTracking()
    {
        _applicationAudioUsageTracker?.Stop();
        _applicationUsageTracker?.Stop();
    }

    private async void ShowApplicationUsageReport()
    {
        if (_applicationUsageReportWindow is { IsVisible: true } existing)
        {
            existing.Activate();
            return;
        }
        try
        {
            if (_applicationUsageTracker is not null)
                await _applicationUsageTracker.FlushAsync();
            _applicationUsageStore ??= new ApplicationUsageStore(_applicationUsageDatabasePath
                ?? throw new InvalidOperationException("O caminho do banco de atividade não foi inicializado."));
            var report = _applicationUsageReportWindow = new ApplicationUsageReportWindow(_applicationUsageStore) { Owner = this };
            report.Closed += (_, _) => _applicationUsageReportWindow = null;
            report.Show();
            report.Activate();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or TimeoutException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show($"Não foi possível abrir o relatório de uso: {exception.Message}", "Relatório de uso", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void TodoTaskSolutionDescriptionToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTodoTaskSolutionSetting) return;
        _settings.AllowTodoTaskSolutionDescription = TodoTaskSolutionDescriptionToggle.IsChecked == true;
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(_settings.AllowTodoTaskSolutionDescription
                ? "Descrição da solução nas tarefas ativada."
                : "Descrição da solução nas tarefas desativada.", true);
            _todoTaskPanel?.Refresh();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar a preferência de descrição da solução: {exception.Message}", false);
        }
    }

    private void NotificationSchedule_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingNotificationSchedule) return;
        _settings.NotificationScheduleEnabled = NotificationScheduleToggle.IsChecked == true;
        SaveNotificationSchedule();
    }

    private void RemoteTaskNotifications_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingNotificationSchedule) return;
        _settings.NotifyRemoteTodoTasks = RemoteTaskNotificationsToggle.IsChecked == true;
        SaveNotificationSchedule();
    }

    private void NotificationDays_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingNotificationSchedule) return;
        _settings.NotificationWeekdays = NotificationWeekdaysToggle.IsChecked == true;
        _settings.NotificationSaturdays = NotificationSaturdayToggle.IsChecked == true;
        _settings.NotificationSundays = NotificationSundayToggle.IsChecked == true;
        SaveNotificationSchedule();
    }

    private void NotificationTime_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingNotificationSchedule) return;
        if (NotificationStartCombo.SelectedItem is string start) _settings.NotificationStartTime = start;
        if (NotificationEndCombo.SelectedItem is string end) _settings.NotificationEndTime = end;
        SaveNotificationSchedule();
    }

    private void SaveNotificationSchedule()
    {
        try
        {
            _settingsStore.Save(_settings);
            SetStatus("Horário de notificações salvo.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar o horário de notificações: {exception.Message}", false);
        }
    }

    private bool IsNotificationTimeAllowed(DateTime now)
    {
        if (!_settings.NotificationScheduleEnabled) return true;
        if (!TimeSpan.TryParse(_settings.NotificationStartTime, out var start) ||
            !TimeSpan.TryParse(_settings.NotificationEndTime, out var end))
            return true;
        var time = now.TimeOfDay;
        if (start == end) return false;
        var scheduleDay = start > end && time < end ? now.AddDays(-1).DayOfWeek : now.DayOfWeek;
        var allowedDay = scheduleDay switch
        {
            DayOfWeek.Saturday => _settings.NotificationSaturdays,
            DayOfWeek.Sunday => _settings.NotificationSundays,
            _ => _settings.NotificationWeekdays
        };
        if (!allowedDay) return false;
        return start < end ? time >= start && time < end : time >= start || time < end;
    }

    private static void SelectAdvancedSound(ComboBox combo, string sound)
    {
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, sound, StringComparison.Ordinal)) ?? combo.Items[0];
    }

    private void AdvancedSoundSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingAdvancedSoundSettings || sender is not ComboBox combo || combo.SelectedItem is not ComboBoxItem selected || selected.Tag is not string sound)
            return;

        switch (combo.Name)
        {
            case nameof(ShortcutSoundCombo): _settings.ShortcutActivatedSound = sound; break;
            case nameof(VoiceCommandSoundCombo): _settings.VoiceCommandFoundSound = sound; break;
            case nameof(JeySoundCombo): _settings.JeyRecognizedSound = sound; break;
            case nameof(TaskReminderSoundCombo): _settings.TaskReminderSound = sound; break;
            case nameof(TaskStepCompletedSoundCombo): _settings.TodoTaskStepCompletedSound = sound; break;
            case nameof(TodoTaskCompletedSoundCombo): _settings.TodoTaskCompletedSound = sound; break;
            default: return;
        }

        try
        {
            _settingsStore.Save(_settings);
            SetStatus("Preferência de som salva.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar a preferência de som: {exception.Message}", false);
        }
    }

    private void PreviewSignalSound_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string signal }) return;
        switch (signal)
        {
            case "shortcut": ActivationSoundService.PlayShortcutActivated(GetSelectedSound(ShortcutSoundCombo)); break;
            case "voice": ActivationSoundService.PlayVoiceCommandFound(GetSelectedSound(VoiceCommandSoundCombo)); break;
            case "jey": ActivationSoundService.PlayJeyRecognized(GetSelectedSound(JeySoundCombo)); break;
            case "reminder": ActivationSoundService.PlayTaskReminder(GetSelectedSound(TaskReminderSoundCombo)); break;
            case "taskStep": ActivationSoundService.PlayTaskStepCompleted(GetSelectedSound(TaskStepCompletedSoundCombo)); break;
            case "taskCompleted": ActivationSoundService.PlayTodoTaskCompleted(GetSelectedSound(TodoTaskCompletedSoundCombo)); break;
        }
    }

    private static string GetSelectedSound(ComboBox combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? ActivationSoundService.None;

    private void ShowAboutPage()
    {
        _navigation.ShowAbout();
        CommandsList.Visibility = Visibility.Collapsed;
        SettingsTabs.Visibility = Visibility.Collapsed;
        SettingsRetryButton.Visibility = Visibility.Collapsed;
        FooterHints.Visibility = Visibility.Visible;
        AboutPage.Visibility = Visibility.Visible;
        JeySettingsPage.Visibility = Visibility.Collapsed;
        SearchBox.Visibility = Visibility.Collapsed;
        ManageButton.Content = "Voltar aos comandos";
        PageTitle.Text = "Sobre";
        PageSubtitle.Text = "Informações e atualizações do JMD";
        AboutVersionText.Text = GetInstalledVersion();
        UpdateStatusText.Text = "Verifique se há uma versão mais recente no GitHub.";
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        SilentUpdateToggle.Visibility = Visibility.Collapsed;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void AboutProjectLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private static string GetInstalledVersion()
        => GetInformationalVersion().Split('+')[0];

    private static string GetInformationalVersion()
        => Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
           ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
           ?? "desconhecida";

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
        => await CheckForUpdatesAsync(installWhenAvailable: false);

    public async Task UpdateFromCommandLineAsync()
    {
        ShowAboutPage();
        await CheckForUpdatesAsync(installWhenAvailable: true);
    }

    private async Task<string> CheckForUpdatesAsync(bool installWhenAvailable)
    {
        if (TryShowGitHubRateLimitWait()) return "error";
        if (_checkingUpdates) return "error";
        _checkingUpdates = true;
        var shouldInstall = false;
        var updateState = "error";
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        SilentUpdateToggle.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = "Consultando a versão mais recente no GitHub…";
        try
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("JMD-App");
            using var response = await client.GetAsync("https://api.github.com/repos/deggau/jmd/releases/latest");
            var responseBody = await response.Content.ReadAsStringAsync();
            if (HandleGitHubRateLimitResponse(response, responseBody)) return "error";
            response.EnsureSuccessStatusCode();
            ClearGitHubRateLimitRetryAt();
            using var json = JsonDocument.Parse(responseBody);
            var latestTag = json.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
            var installed = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                            ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString();
            installed = installed?.Split('+')[0];
            if (installed is null || latestTag is null || !Version.TryParse(installed, out var currentVersion) || !Version.TryParse(latestTag, out var latestVersion))
                throw new InvalidDataException("O GitHub retornou uma versão inválida.");

            if (ReleaseVersionComparison.IsUpdateAvailable(installed, latestTag))
            {
                updateState = "available";
                UpdateStatusText.Text = $"Nova versão disponível: {latestVersion} (instalada: {currentVersion}).";
                if (installWhenAvailable)
                    shouldInstall = true;
                else
                {
                    SilentUpdateToggle.IsChecked = _settings.SilentUpdatesEnabled;
                    SilentUpdateToggle.Visibility = Visibility.Visible;
                    InstallUpdateButton.Visibility = Visibility.Visible;
                }
            }
            else
            {
                updateState = "current";
                UpdateStatusText.Text = $"Você já está usando a versão mais recente ({currentVersion}).";
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or KeyNotFoundException)
        {
            UpdateStatusText.Text = $"Não foi possível verificar atualizações: {exception.Message}";
        }
        finally
        {
            _checkingUpdates = false;
        }
        if (shouldInstall) await InstallUpdateAsync();
        return updateState;
    }

    private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
        => await InstallUpdateAsync();

    private async Task InstallUpdateAsync()
    {
        if (TryShowGitHubRateLimitWait()) return;
        if (_checkingUpdates) return;
        _checkingUpdates = true;
        InstallUpdateButton.IsEnabled = false;
        string? downloadDirectory = null;
        var installerStarted = false;
        try
        {
            UpdateStatusText.Text = "Baixando e validando o instalador…";
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("JMD-App");
            using var releaseResponse = await client.GetAsync("https://api.github.com/repos/deggau/jmd/releases/latest");
            var responseBody = await releaseResponse.Content.ReadAsStringAsync();
            if (HandleGitHubRateLimitResponse(releaseResponse, responseBody)) return;
            releaseResponse.EnsureSuccessStatusCode();
            ClearGitHubRateLimitRetryAt();
            using var release = JsonDocument.Parse(responseBody);

            var root = release.RootElement;
            var tag = root.GetProperty("tag_name").GetString();
            var version = tag?.TrimStart('v', 'V');
            if (version is null || !Version.TryParse(version, out _))
                throw new InvalidDataException("O GitHub retornou uma versão inválida.");

            var installerName = $"JMD-{version}-win-x64-setup.exe";
            var assets = root.GetProperty("assets").EnumerateArray().ToArray();
            var installerAsset = assets.FirstOrDefault(asset =>
                string.Equals(asset.GetProperty("name").GetString(), installerName, StringComparison.Ordinal));
            var checksumAsset = assets.FirstOrDefault(asset =>
                string.Equals(asset.GetProperty("name").GetString(), $"{installerName}.sha256", StringComparison.Ordinal));
            if (installerAsset.ValueKind == JsonValueKind.Undefined || checksumAsset.ValueKind == JsonValueKind.Undefined)
                throw new InvalidDataException("A release não contém o instalador x64 e seu checksum SHA-256.");

            var installerUri = GetGitHubAssetUri(installerAsset);
            var checksumUri = GetGitHubAssetUri(checksumAsset);
            var expectedHashText = await client.GetStringAsync(checksumUri);
            var expectedHash = expectedHashText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (expectedHash is null || expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
                throw new InvalidDataException("O checksum SHA-256 publicado é inválido.");

            downloadDirectory = Path.Combine(Path.GetTempPath(), $"JMD-Update-{Guid.NewGuid():N}");
            Directory.CreateDirectory(downloadDirectory);
            var installerPath = Path.Combine(downloadDirectory, installerName);
            UpdateDownloadProgress.IsIndeterminate = true;
            UpdateDownloadProgress.Value = 0;
            UpdateDownloadProgress.Visibility = Visibility.Visible;
            UpdateProgressText.Text = "Conectando ao servidor para baixar o instalador…";
            UpdateProgressText.Visibility = Visibility.Visible;
            CheckUpdatesButton.IsEnabled = false;

            using (var installerResponse = await client.GetAsync(installerUri, HttpCompletionOption.ResponseHeadersRead))
            {
                installerResponse.EnsureSuccessStatusCode();
                var totalBytes = installerResponse.Content.Headers.ContentLength;
                await using var installerStream = await installerResponse.Content.ReadAsStreamAsync();
                await using var output = new FileStream(installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var buffer = new byte[81920];
                long downloadedBytes = 0;
                int bytesRead;
                while ((bytesRead = await installerStream.ReadAsync(buffer)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, bytesRead));
                    downloadedBytes += bytesRead;
                    if (totalBytes is > 0)
                    {
                        var fraction = Math.Clamp((double)downloadedBytes / totalBytes.Value, 0, 1);
                        UpdateDownloadProgress.IsIndeterminate = false;
                        UpdateDownloadProgress.Value = fraction * 100;
                        UpdateProgressText.Text = $"Baixando instalador… {fraction:P0}";
                    }
                    else
                    {
                        UpdateProgressText.Text = "Baixando instalador…";
                    }
                }
            }

            UpdateDownloadProgress.IsIndeterminate = false;
            UpdateDownloadProgress.Value = 100;
            UpdateProgressText.Text = "Download concluído. Validando checksum SHA-256…";
            await using (var downloadedInstaller = File.OpenRead(installerPath))
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(downloadedInstaller));
                if (!CryptographicOperations.FixedTimeEquals(
                        Convert.FromHexString(actualHash), Convert.FromHexString(expectedHash)))
                    throw new InvalidDataException("O checksum SHA-256 do instalador não confere; a atualização foi cancelada.");
            }

            var startedProcess = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = _settings.SilentUpdatesEnabled ? "/S" : string.Empty,
                UseShellExecute = true
            });
            if (startedProcess is null)
                throw new InvalidOperationException("O Windows não iniciou o instalador.");
            installerStarted = true;
            RecordActionHistory("Atualização do JMD", GetInstalledVersion(), version);
            UpdateProgressText.Text = "Checksum válido. Iniciando o instalador…";
            PrepareForExit();
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception exception)
        {
            UpdateStatusText.Text = $"Não foi possível iniciar a atualização: {exception.Message}";
        }
        finally
        {
            InstallUpdateButton.IsEnabled = true;
            CheckUpdatesButton.IsEnabled = true;
            _checkingUpdates = false;
            if (!installerStarted)
            {
                UpdateDownloadProgress.Visibility = Visibility.Collapsed;
                UpdateProgressText.Visibility = Visibility.Collapsed;
            }
            if (!installerStarted && downloadDirectory is not null)
            {
                try { Directory.Delete(downloadDirectory, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void SilentUpdateToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings is null || SilentUpdateToggle is null) return;
        _settings.SilentUpdatesEnabled = SilentUpdateToggle.IsChecked == true;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdateStatusText.Text = $"A preferência de atualização silenciosa não pôde ser salva: {exception.Message}";
        }
    }

    private bool TryShowGitHubRateLimitWait()
    {
        var retryAtUtc = _settings.GitHubReleaseRateLimitRetryAtUtc;
        if (retryAtUtc is null) return false;
        if (retryAtUtc <= DateTimeOffset.UtcNow)
        {
            ClearGitHubRateLimitRetryAt();
            return false;
        }

        InstallUpdateButton.Visibility = Visibility.Collapsed;
        SilentUpdateToggle.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = FormatGitHubRateLimitWait(retryAtUtc.Value);
        return true;
    }

    private bool HandleGitHubRateLimitResponse(HttpResponseMessage response, string responseBody)
    {
        var hasNoRequestsRemaining = response.Headers.TryGetValues("X-RateLimit-Remaining", out var remainingValues) &&
                                     string.Equals(remainingValues.FirstOrDefault(), "0", StringComparison.Ordinal);
        var isRateLimited = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ||
                            responseBody.Contains("rate limit", StringComparison.OrdinalIgnoreCase) ||
                            response.StatusCode == System.Net.HttpStatusCode.Forbidden && hasNoRequestsRemaining;
        if (!isRateLimited)
            return false;

        var retryAtUtc = GetGitHubRateLimitRetryAt(response) ?? DateTimeOffset.UtcNow.AddMinutes(1);
        _settings.GitHubReleaseRateLimitRetryAtUtc = retryAtUtc;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        UpdateStatusText.Text = FormatGitHubRateLimitWait(retryAtUtc);
        return true;
    }

    private static DateTimeOffset? GetGitHubRateLimitRetryAt(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Date is { } retryDate) return retryDate.ToUniversalTime();
        if (retryAfter?.Delta is { } retryDelay) return DateTimeOffset.UtcNow.Add(retryDelay);

        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values) &&
            long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds))
        {
            try { return DateTimeOffset.FromUnixTimeSeconds(unixSeconds); }
            catch (ArgumentOutOfRangeException) { }
        }
        return null;
    }

    private static string FormatGitHubRateLimitWait(DateTimeOffset retryAtUtc)
        => $"O limite de consultas do GitHub foi atingido. Tente novamente após {retryAtUtc.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm:ss", CultureInfo.CurrentCulture)}.";

    private void ClearGitHubRateLimitRetryAt()
    {
        if (_settings.GitHubReleaseRateLimitRetryAtUtc is null) return;
        _settings.GitHubReleaseRateLimitRetryAtUtc = null;
        try { _settingsStore.Save(_settings); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static Uri GetGitHubAssetUri(JsonElement asset)
    {
        var url = asset.GetProperty("browser_download_url").GetString();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A release contém um link de download inválido.");
        return uri;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        var dynamicMatch = FindTypedWorkflowMatch(query);
        foreach (var command in _commands)
        {
            var phrases = command.VoicePhrasesDisplay
                .Replace("Jey:", string.Empty, StringComparison.CurrentCultureIgnoreCase)
                .Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var fields = new[] { command.Name, command.Description, command.Shortcut };
            var exactMatch = fields.Any(field => string.Equals(field, query, StringComparison.CurrentCultureIgnoreCase)) ||
                phrases.Any(phrase => string.Equals(phrase, query, StringComparison.CurrentCultureIgnoreCase));
            var startsWithMatch = fields.Any(field => field.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) ||
                phrases.Any(phrase => phrase.StartsWith(query, StringComparison.CurrentCultureIgnoreCase));
            var containsMatch = fields.Any(field => field.Contains(query, StringComparison.CurrentCultureIgnoreCase)) ||
                phrases.Any(phrase => phrase.Contains(query, StringComparison.CurrentCultureIgnoreCase));

            command.SearchRank = query.Length == 0 || exactMatch ? 0 : startsWithMatch ? 1 : 2;
            var workflow = _settings.CustomShortcuts.FirstOrDefault(workflow => workflow.Id == command.Id);
            command.Visible = (workflow is null || IsWorkflowAvailableForWindow(workflow, _previousWindow)) &&
                (query.Length == 0 || containsMatch || command.Id == dynamicMatch?.CommandId);
        }
        _commandView?.Refresh();
    }

    private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_navigation.CurrentPage != AppPage.Palette || _hotkeysPausedForSearch) return;
        _hotkeysPausedForSearch = true;
        _hotkeys?.UnregisterAll();
    }

    private void SearchBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_hotkeysPausedForSearch) return;
        _hotkeysPausedForSearch = false;
        if (_navigation.CurrentPage == AppPage.Palette && !_hotkeysPausedForSettings)
            RegisterConfiguredShortcuts(resetRegistrations: true);
    }

    private bool TryFindCommandForSearchShortcut(KeyEventArgs e)
    {
        if (!SearchBox.IsKeyboardFocusWithin) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return false;

        var modifiers = Keyboard.Modifiers;
        if (IsKeyDown(0x11)) modifiers |= ModifierKeys.Control;
        if (IsKeyDown(0x12)) modifiers |= ModifierKeys.Alt;
        if (IsKeyDown(0x10)) modifiers |= ModifierKeys.Shift;
        if (IsKeyDown(VkLWin) || IsKeyDown(VkRWin)) modifiers |= ModifierKeys.Windows;
        if (modifiers == ModifierKeys.None) return false;
        var shortcutModifiers = ShortcutModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Control)) shortcutModifiers |= ShortcutModifiers.Control;
        if (modifiers.HasFlag(ModifierKeys.Alt)) shortcutModifiers |= ShortcutModifiers.Alt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) shortcutModifiers |= ShortcutModifiers.Shift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) shortcutModifiers |= ShortcutModifiers.Windows;
        var binding = new ShortcutBinding(shortcutModifiers, KeyInterop.VirtualKeyFromKey(key));

        var command = _commands.FirstOrDefault(candidate =>
            ShortcutParser.TryParse(GetShortcut(candidate.Id), out var configured, out _) && configured == binding);
        if (command is null) return false;

        SearchBox.Text = binding.ToString();
        SearchBox.CaretIndex = SearchBox.Text.Length;
        return true;
    }

    private void TestButton_Click(object sender, RoutedEventArgs e)
    {
        var result = FormatText(TestInput.Text);
        TestOutput.Text = result.Success ? result.Value! : result.Error ?? "Não foi possível converter a entrada.";
        TestOutput.Foreground = result.Success
            ? new SolidColorBrush(Color.FromRgb(180, 243, 106))
            : new SolidColorBrush(Color.FromRgb(255, 145, 135));
    }

    private void SqlDelimiterPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SqlDelimiterPicker.SelectedItem is not ComboBoxItem selected) return;
        var tag = selected.Tag as string;
        _settings.PreferredDelimiter = tag switch
        {
            "" => null,
            "newline" => "\r\n",
            _ => tag
        };
        try
        {
            _settingsStore.Save(_settings);
            SetStatus(_settings.PreferredDelimiter is null ? "Detecção automática ativada." : "Delimitador preferido salvo.", true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Não foi possível salvar a preferência: {exception.Message}", false);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_editingInlineCommand is { } editing && Keyboard.FocusedElement is TextBox { Tag: string focusedId } && focusedId == editing.Id)
        {
            if (e.Key == Key.Escape)
            {
                CancelInlineShortcutEdit();
                e.Handled = true;
            }
            return;
        }
        if (TryFindCommandForSearchShortcut(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            HideToBackground();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _navigation.CurrentPage == AppPage.Palette &&
                 (SearchBox.IsKeyboardFocusWithin || CommandsList.IsKeyboardFocusWithin))
        {
            var dynamicMatch = FindTypedWorkflowMatch(SearchBox.Text);
            if (dynamicMatch is not null)
            {
                _ = ExecuteCommandAsync(dynamicMatch.CommandId, dynamicMatch.Variables, dynamicMatch.MatchedPhrase);
                e.Handled = true;
                return;
            }
            var selected = CommandsList.SelectedItem as CommandRow;
            if (selected is null || !selected.Visible)
                selected = GetFirstVisibleCommand();
            if (selected is not null)
            {
                _ = ExecuteCommandAsync(selected.Id);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Down && SearchBox.IsKeyboardFocusWithin && _commands.Count > 0)
        {
            var first = GetFirstVisibleCommand();
            if (first is not null)
            {
                CommandsList.SelectedItem = first;
                CommandsList.Focus();
                Keyboard.Focus(CommandsList);
            }
        }
        else if (e.Key == Key.Up && CommandsList.IsKeyboardFocusWithin &&
                 CommandsList.SelectedItem is CommandRow selected &&
                 ReferenceEquals(selected, GetFirstVisibleCommand()))
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
        }
    }

    private CommandRow? GetFirstVisibleCommand()
        => _commandView?.Cast<CommandRow>().FirstOrDefault()
            ?? _commands.FirstOrDefault(command => command.Visible);

    private async Task ExecuteCommandAsync(string id, IReadOnlyDictionary<string, string>? dynamicVariables = null, string? matchedPhrase = null)
    {
        HideToBackground();
        if (_settings.DisabledCommands.Contains(id))
        {
            Notify("JMD", "Esse comando está desativado. Ative-o em Gerenciar atalhos.", false);
            return;
        }
        var commandName = _commands.FirstOrDefault(command => command.Id == id)?.Name ?? id;
        var filterDescription = DescribeCommandFilter(SearchBox.Text.Trim(), matchedPhrase);
        var executionContext = new CommandExecutionContext { FilterDescription = filterDescription };
        var previousExecutionContext = _commandExecutionContext.Value;
        _commandExecutionContext.Value = executionContext;
        try
        {
            if (id == "clipboard") await TransformClipboardAsync();
            if (id == "selection") await TransformSelectionFromPaletteAsync();
            if (id is "upperCase" or "lowerCase" or "titleCase") await TransformTextCaseFromPaletteAsync(id);
            if (id is "jsonPretty" or "jsonCompact")
                await TransformStructuredDataFromPaletteAsync(id == "jsonPretty" ? StructuredDataLayout.Pretty : StructuredDataLayout.Compact);
            if (id == "snippets") await InsertSavedSnippetAsync();
            if (id == "saveSnippet") await CaptureSnippetAsync();
            if (id == "todoAppendSelection") await AppendSelectionToTodoTaskAsync();
            if (id == "screenShare") await StartAndroidScreenShareFromDesktopAsync();
            if (SystemPowerCommandCatalog.TryGet(id, out _) && !ExecuteSystemPowerCommand(id))
            {
                executionContext.Failed = true;
                executionContext.FailureMessage = "Não foi possível executar o comando de energia.";
            }
            if (id == "createCustomShortcut") CreateCustomShortcutFromDialog();
            if (_settings.CustomShortcuts.FirstOrDefault(shortcut => shortcut.Id == id) is { } customShortcut)
                await RunCustomWorkflowAsync(customShortcut, dynamicVariables: dynamicVariables, matchedPhrase: matchedPhrase);
        }
        catch (Exception exception)
        {
            executionContext.Failed = true;
            executionContext.FailureMessage = exception.ToString();
            CriticalErrorLog.Write($"Executar comando pela paleta ({commandName})", exception);
            SetStatus($"Falha ao executar {commandName}: {exception.Message}", false, exception.ToString());
        }
        finally { _commandExecutionContext.Value = previousExecutionContext; }

        if (!executionContext.HistoryRecorded)
            RecordActionHistory(executionContext.Failed ? $"Falha ao executar: {commandName}" : $"Executar: {commandName}",
                string.Empty, filterDescription, isFailure: executionContext.Failed, failureDetails: executionContext.FailureMessage);
    }

    private bool ExecuteSystemPowerCommand(string commandId)
    {
        if (!SystemPowerCommandCatalog.TryGet(commandId, out var command)) return false;
        try
        {
            _computerPower.Execute(command.Action);
            return true;
        }
        catch (Exception exception)
        {
            CriticalErrorLog.Write($"Executar comando do sistema {command.Id}", exception);
            SetStatus($"Não foi possível executar ‘{command.Name}’: {exception.Message}", false, exception.ToString());
            return false;
        }
    }

    internal async Task<JmdCliResponse> ExecuteCliRequestAsync(JmdCliRequest request)
    {
        if (!Dispatcher.CheckAccess())
            return await Dispatcher.InvokeAsync(() => ExecuteCliRequestAsync(request)).Task.Unwrap();
        if (request.Operation == "activate")
        {
            ShowPalette();
            return new JmdCliResponse(true, "Janela do JMD ativada.", 0);
        }
        if (request.Operation == "browserAudio")
        {
            if (!_settings.ApplicationUsageTrackingEnabled)
                return new JmdCliResponse(false, "O registro de uso de aplicativos está desativado.", 1);
            try
            {
                var segment = System.Text.Json.JsonSerializer.Deserialize<BrowserAudioSegment>(request.Query,
                    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                if (segment is null || !string.Equals(segment.Operation, "audioSegment", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(segment.Site) ||
                    !DateTimeOffset.TryParse(segment.StartedAt, out var startedAt) || !DateTimeOffset.TryParse(segment.EndedAt, out var endedAt) || endedAt <= startedAt)
                    return new JmdCliResponse(false, "O segmento de áudio do navegador é inválido.", 1);
                _applicationUsageStore ??= new ApplicationUsageStore(_applicationUsageDatabasePath
                    ?? throw new InvalidOperationException("O caminho do banco de atividade não foi inicializado."));
                var browser = string.Equals(segment.Browser, "Edge", StringComparison.OrdinalIgnoreCase) ? "Microsoft Edge" : "Google Chrome";
                _applicationUsageStore.SaveAudioSession(new ApplicationAudioUsageSession(
                    string.IsNullOrWhiteSpace(segment.RequestId) ? Guid.NewGuid().ToString("N") : segment.RequestId,
                    startedAt, endedAt,
                    browser, "Saída", Math.Max(1, (long)Math.Round((endedAt - startedAt).TotalSeconds)), segment.Site));
                return new JmdCliResponse(true, "Áudio do navegador registrado.", 0);
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or FormatException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                return new JmdCliResponse(false, exception.Message, 1);
            }
        }
        if (request.Operation == "list")
        {
            var lines = _commands.OrderBy(command => command.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select((command, index) => request.Verbose
                    ? $"{index + 1}. {command.Name}{Environment.NewLine}   Atalho: {command.Shortcut}{Environment.NewLine}   Estado: {(_settings.DisabledCommands.Contains(command.Id) ? "desativado" : "ativo")}{Environment.NewLine}   {command.Description}"
                    : $"{index + 1}. {command.Name} [{command.Shortcut}]");
            return new JmdCliResponse(true, string.Join(Environment.NewLine, lines), 0);
        }
        if (request.Operation == "invalid")
            return new JmdCliResponse(false, request.Query, 2);
        if ((request.Operation is "search" or "execute" or "run") && string.IsNullOrWhiteSpace(request.Query) && request.Operation != "run")
            return new JmdCliResponse(false, "Informe o texto para a busca. Use jmd -help para ver as opções.", 2);
        if (request.Operation is not ("search" or "execute" or "run" or "complete"))
            return new JmdCliResponse(false, "Opção da CLI desconhecida. Use jmd -help.", 2);

        var results = request.Operation == "complete"
            ? _commands.Where(command => command.Name.StartsWith(request.Query, StringComparison.CurrentCultureIgnoreCase)).OrderBy(command => command.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
            : string.IsNullOrWhiteSpace(request.Query)
                ? _commands.OrderBy(command => command.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
                : GetCliSearchResults(request.Query);
        if (request.Operation == "complete")
            return new JmdCliResponse(true, string.Join(Environment.NewLine, results.Select(command => command.Name)), 0);
        if (results.Count == 0)
            return new JmdCliResponse(false, $"Comando não encontrado: {request.Query}", 1);
        if (request.Operation == "search")
        {
            var lines = results.Select((command, index) => request.Verbose
                ? $"{index + 1}. {command.Name}{Environment.NewLine}   Atalho: {command.Shortcut}{Environment.NewLine}   Estado: {(_settings.DisabledCommands.Contains(command.Id) ? "desativado" : "ativo")}{Environment.NewLine}   {command.Description}"
                : $"{index + 1}. {command.Name} [{command.Shortcut}]");
            return new JmdCliResponse(true, string.Join(Environment.NewLine, lines), 0);
        }

        var selectedIndex = JmdCommandLinePolicy.ResolveSelectedIndex(request.Operation, request.Index);
        if (!JmdCommandLinePolicy.IsValidSelectedIndex(selectedIndex, results.Count))
            return new JmdCliResponse(false, $"Não existe resultado número {request.Index}.", 1);
        var command = results[selectedIndex];
        if (_settings.DisabledCommands.Contains(command.Id))
            return new JmdCliResponse(false, $"O comando ‘{command.Name}’ está desativado.", 2);

        var dynamicMatch = FindTypedWorkflowMatch(request.Query);
        var isJeyPhraseMatch = dynamicMatch?.CommandId == command.Id;
        var filterDescription = DescribeCommandFilter(request.Query, isJeyPhraseMatch ? dynamicMatch!.MatchedPhrase : null);
        HideToBackground();
        var executionState = new CommandExecutionContext { FilterDescription = filterDescription };
        var previousExecutionState = _commandExecutionContext.Value;
        _commandExecutionContext.Value = executionState;
        bool succeeded;
        try
        {
            succeeded = await HandleHotkeyAsync(command.Id,
                dynamicVariables: isJeyPhraseMatch ? dynamicMatch!.Variables : null,
                matchedPhrase: isJeyPhraseMatch ? dynamicMatch!.MatchedPhrase : null);
        }
        finally { _commandExecutionContext.Value = previousExecutionState; }
        if (!succeeded || executionState.Failed)
        {
            if (!executionState.HistoryRecorded)
                RecordActionHistory($"Falha ao executar pela CLI: {command.Name}", string.Empty, filterDescription,
                    isFailure: true, failureDetails: executionState.FailureMessage);
            return new JmdCliResponse(false, $"Falha ao executar o comando: {command.Name}{Environment.NewLine}{filterDescription}", 2);
        }
        if (!executionState.HistoryRecorded)
            RecordActionHistory($"Executar pela CLI: {command.Name}", string.Empty, filterDescription);
        return new JmdCliResponse(true, $"Comando acionado: {command.Name}{Environment.NewLine}{filterDescription}", 0);
    }

    private static string DescribeCommandFilter(string query, string? matchedPhrase)
        => !string.IsNullOrWhiteSpace(matchedPhrase)
            ? $"Filtro Jey: \"{matchedPhrase}\" (busca: \"{query.Trim()}\")"
            : string.IsNullOrWhiteSpace(query) ? "Filtro: lista completa" : $"Filtro: \"{query.Trim()}\"";

    private List<CommandRow> GetCliSearchResults(string query)
    {
        var exactWorkflow = _settings.CustomShortcuts.FirstOrDefault(shortcut =>
            string.Equals(shortcut.Name.Trim(), query.Trim(), StringComparison.CurrentCultureIgnoreCase));
        SearchBox.Text = query.Trim();
        var results = CommandsList.Items.OfType<CommandRow>().ToList();
        if (exactWorkflow is not null && _commands.FirstOrDefault(command => command.Id == exactWorkflow.Id) is { } exactCommand)
        {
            results.Remove(exactCommand);
            results.Insert(0, exactCommand);
        }
        else if (FindTypedWorkflowMatch(query) is { } dynamicMatch && _commands.FirstOrDefault(command => command.Id == dynamicMatch.CommandId) is { } dynamicCommand)
        {
            results.Remove(dynamicCommand);
            results.Insert(0, dynamicCommand);
        }
        return results;
    }

    private async Task TransformSelectionFromPaletteAsync()
    {
        if (_previousWindow == IntPtr.Zero)
        {
            Notify("JMD", "Não foi possível identificar o aplicativo com a seleção.", false);
            return;
        }
        if (_keyboard.GetForegroundWindow() != _previousWindow)
        {
            SetForegroundWindow(_previousWindow);
            await Task.Delay(80);
        }
        if (_keyboard.GetForegroundWindow() != _previousWindow)
        {
            Notify("JMD", "Não foi possível devolver o foco ao aplicativo com a seleção.", false);
            return;
        }
        await TransformSelectionAsync();
    }

    private async Task TransformTextCaseFromPaletteAsync(string id)
    {
        if (_previousWindow == IntPtr.Zero || _keyboard.GetForegroundWindow() != _previousWindow)
        {
            if (_previousWindow == IntPtr.Zero || !SetForegroundWindow(_previousWindow))
            {
                Notify("JMD", "Não foi possível devolver o foco ao aplicativo com a seleção.", false);
                return;
            }
            await Task.Delay(80);
        }
        if (_keyboard.GetForegroundWindow() != _previousWindow)
        {
            Notify("JMD", "Não foi possível devolver o foco ao aplicativo com a seleção.", false);
            return;
        }
        await TransformTextCaseAsync(id);
    }

    private async Task TransformTextCaseAsync(string id, VoiceCommandInvocation? voiceCommand = null)
    {
        if (_conversionRunning) return;
        var (name, transform) = id switch
        {
            "upperCase" => ("UpperCase", (Func<string, string>)TextCaseTransform.Upper),
            "lowerCase" => ("LowerCase", (Func<string, string>)TextCaseTransform.Lower),
            _ => ("TitleCase", (Func<string, string>)TextCaseTransform.Title)
        };
        _conversionRunning = true;
        try
        {
            var result = await _selectionTransformer.ExecuteAsync(
                input => TransformationResult.Ok(transform(input)), allowClipboardFallback: false);
            var historyId = result.Success ? RecordSelectionHistory(name, result, voiceCommand) : null;
            Notify("JMD", result.Success ? $"Texto selecionado transformado para {name}." : result.Message, result.Success, historyId);
        }
        catch (Exception exception) { Notify("JMD", $"Falha ao transformar a seleção: {exception.Message}", false); }
        finally { _conversionRunning = false; }
    }

    private async Task TransformStructuredDataFromPaletteAsync(StructuredDataLayout layout)
    {
        if (_previousWindow == IntPtr.Zero)
        {
            Notify("JMD", "Não foi possível identificar a janela ativa para substituir o texto.", false);
            return;
        }
        if (_keyboard.GetForegroundWindow() != _previousWindow)
        {
            SetForegroundWindow(_previousWindow);
            await Task.Delay(80);
        }
        if (_keyboard.GetForegroundWindow() != _previousWindow)
        {
            Notify("JMD", "Não foi possível devolver o foco ao aplicativo com o texto.", false);
            return;
        }
        await TransformStructuredDataAsync(layout);
    }

    private async Task TransformStructuredDataAsync(StructuredDataLayout layout, VoiceCommandInvocation? voiceCommand = null)
    {
        if (_conversionRunning) return;
        _conversionRunning = true;
        StructuredDataFormat? detectedFormat = null;
        try
        {
            var result = await _selectionTransformer.ExecuteAsync(input =>
            {
                var formatted = _structuredDataFormatter.Transform(input, layout);
                detectedFormat = formatted.Format;
                return formatted.Transformation;
            });
            if (result.Success && result.BeforeValue is not null && result.AfterValue is not null)
            {
                var formatName = detectedFormat == StructuredDataFormat.Json ? "JSON" : "XML";
                var verb = layout == StructuredDataLayout.Pretty ? "Formatar" : "Compactar";
                var commandName = $"{verb} {formatName}";
                if (result.UsedClipboardFallback) commandName += " (clipboard)";
                var historyId = RecordSelectionHistory(commandName, result, voiceCommand);
                var action = layout == StructuredDataLayout.Pretty ? "formatado" : "compactado";
                var subject = detectedFormat == StructuredDataFormat.Json ? "JSON" : "XML";
                var target = result.UsedClipboardFallback ? "O texto do clipboard foi" : "O texto selecionado foi";
                Notify("JMD", $"{target} {subject} {action}.", true, historyId);
            }
            else
            {
                Notify("JMD", result.Message, false);
            }
        }
        catch (Exception exception) { Notify("JMD", $"Falha ao transformar JSON/XML: {exception.Message}", false); }
        finally { _conversionRunning = false; }
    }

    private long? RecordSelectionHistory(string commandName, SelectionTransformResult result, VoiceCommandInvocation? voiceCommand = null)
    {
        if (!result.Success || result.BeforeValue is null || result.AfterValue is null || _historyStore is null) return null;
        try
        {
            if (voiceCommand is not null)
                return RecordCommandHistory(commandName, result.BeforeValue, result.AfterValue, voiceCommand);
            else if (_historyRecorder?.RecordIfSuccessful(commandName, result, GetConversionSource()) == true)
            {
                RefreshHistory();
                return _historyStore.GetLatest()?.Id;
            }
            return null;
        }
        catch (Exception exception)
        {
            SetStatus($"Transformação concluída, mas não foi possível salvar no histórico: {exception.Message}", false);
            return null;
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!IsVisible || _showingDialog || AndroidSettingsPage.IsVisible) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            if (!IsVisible || IsActive || _showingDialog || AndroidSettingsPage.IsVisible) return;
            if (System.Windows.Application.Current.Windows.OfType<Window>()
                .Any(window => !ReferenceEquals(window, this) && ReferenceEquals(window.Owner, this) && window.IsVisible))
                return;
            HideToBackground();
        }));
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideToBackground();

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_closingForExit) { _applicationToolbox?.Dispose(); return; }
        e.Cancel = true;
        HideToBackground();
    }

    private void Notify(string title, string message, bool success, long? historyId = null,
        TimeSpan? displayDuration = null, NotificationClickTarget? clickTarget = null,
        bool forceJmdNotification = false)
    {
        var duration = displayDuration ?? TimeSpan.FromSeconds(4);
        _recentNotifications.Insert(0, new RecentNotification(
            title, message, clickTarget ?? NotificationClickTarget.ForHistory(historyId), duration));
        if (_recentNotifications.Count > 30)
            _recentNotifications.RemoveRange(30, _recentNotifications.Count - 30);
        _notificationReplayIndex = 0;
        _notificationReplayIsActive = false;
        _notificationReplayGeneration++;

        if (!success && _commandExecutionContext.Value is { } executionState)
        {
            executionState.Failed = true;
            executionState.FailureMessage = message;
        }
        SetStatus(message, success);
        TrayNotification?.Invoke(title, message, forceJmdNotification || _settings.UseJmdNotifications,
            clickTarget ?? NotificationClickTarget.ForHistory(historyId), duration, null);
    }

    private bool RepeatRecentNotification()
    {
        if (_recentNotifications.Count == 0)
        {
            SetStatus("Nenhuma notificação recente para reapresentar.", false);
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (_notificationReplayIsActive && now < _notificationReplayVisibleUntil)
            _notificationReplayIndex = Math.Min(_notificationReplayIndex + 1, _recentNotifications.Count - 1);
        else
            _notificationReplayIndex = 0;

        var notification = _recentNotifications[_notificationReplayIndex];
        _notificationReplayIsActive = true;
        _notificationReplayVisibleUntil = now + notification.DisplayDuration;
        var replayGeneration = ++_notificationReplayGeneration;
        var replayMessage = string.IsNullOrWhiteSpace(notification.Title)
            ? notification.Message
            : $"{notification.Title}\n{notification.Message}";
        TrayNotification?.Invoke(notification.Title, replayMessage, true,
            notification.ClickTarget, notification.DisplayDuration,
            () =>
            {
                if (_notificationReplayGeneration == replayGeneration)
                    _notificationReplayIsActive = false;
            });
        SetStatus($"Notificação reapresentada: {notification.Title}", true);
        return true;
    }

    private sealed record RecentNotification(
        string Title,
        string Message,
        NotificationClickTarget ClickTarget,
        TimeSpan DisplayDuration);

    private sealed class CommandExecutionContext
    {
        public bool Failed { get; set; }
        public bool HistoryRecorded { get; set; }
        public string FilterDescription { get; set; } = string.Empty;
        public string? FailureMessage { get; set; }
    }

    private void ShowJeyProcessingNotification(string message)
    {
        if (_jeyProcessingNotification is { IsVisible: true } current)
        {
            current.UpdateProcessingMessage(message);
            return;
        }

        var notification = new JmdNotificationWindow(message, historyId: null, isProcessing: true);
        PrepareWindowForCaptureExclusion(notification);
        _jeyProcessingNotification = notification;
        notification.Closed += (_, _) =>
        {
            if (ReferenceEquals(_jeyProcessingNotification, notification)) _jeyProcessingNotification = null;
        };
        notification.Show();
    }

    private void CloseJeyProcessingNotification()
    {
        var notification = _jeyProcessingNotification;
        _jeyProcessingNotification = null;
        if (notification?.IsVisible == true) notification.Close();
    }

    private static string WithConversionCounts(string message, int? identified, int? output)
        => ConversionCountSummary.Append(message, identified, output);

    private void SetStatus(string message, bool success, string? details = null)
    {
        StatusText.Text = message;
        StatusText.ToolTip = details ?? message;
        StatusText.Foreground = success
            ? new SolidColorBrush(Color.FromRgb(180, 243, 106))
            : new SolidColorBrush(Color.FromRgb(255, 145, 135));
    }

    private void StatusText_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || string.IsNullOrWhiteSpace(StatusText.Text)) return;
        var details = StatusText.ToolTip as string;
        var message = string.IsNullOrWhiteSpace(details) || details == StatusText.Text
            ? StatusText.Text
            : $"{StatusText.Text}{Environment.NewLine}{Environment.NewLine}{details}";
        try
        {
            System.Windows.Clipboard.SetText(message);
            e.Handled = true;
        }
        catch (Exception exception)
        {
            StatusText.ToolTip = $"Não foi possível copiar a mensagem: {exception.Message}";
        }
    }

    public void PrepareForExit() { _closingForExit = true; _applicationToolbox?.Dispose(); }

    public void DisposeServices()
    {
        foreach (var capture in _desktopScreenCaptures.Values) capture.Cancellation.Cancel();
        if (_jmdroidApiServer is not null) _ = _jmdroidApiServer.DisposeAsync();
        _todoReminderTimer.Stop();
        _backupScheduleTimer.Stop();
        _memoryRefreshTimer.Stop();
        _hotkeyRecoveryTimer.Stop();
        _foregroundAppHotkeyTimer.Stop();
        _benchmarkRecordingTimer.Stop();
        if (_benchmarkRecorder is { } recorder)
        {
            recorder.DataAvailable -= BenchmarkRecording_DataAvailable;
            recorder.RecordingStopped -= BenchmarkRecording_Stopped;
            try { recorder.StopRecording(); } catch (InvalidOperationException) { }
            recorder.Dispose();
            _benchmarkRecorder = null;
        }
        lock (_benchmarkRecordingLock)
        {
            _benchmarkRecordingBuffer?.Dispose();
            _benchmarkRecordingBuffer = null;
        }
        DeleteBenchmarkRecordingFile();
        StopVoiceWakeWord();
        StopHistoryAudioPlayback();
        _applicationUsageTracker?.Dispose();
        _applicationUsageTracker = null;
        _applicationAudioUsageTracker?.Dispose();
        _applicationAudioUsageTracker = null;
        _hotkeys?.Dispose();
        _displayAwake.Dispose();
    }

    private static bool IsKeyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private static bool SetForegroundWindow(IntPtr window) => SetForegroundWindowNative(window);

    private static bool TrySetNativeRoundedCorners(IntPtr window)
    {
        var preference = DwmWindowCornerPreferenceRound;
        return DwmSetWindowAttribute(window, DwmWindowCornerPreferenceAttribute, ref preference, sizeof(int)) == 0;
    }

    private void ApplyRoundedWindowRegion()
    {
        var window = new WindowInteropHelper(this).Handle;
        if (window == IntPtr.Zero || !GetWindowRect(window, out var rect)) return;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var cornerDiameter = Math.Max(1, (int)Math.Round(36 * scale));
        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, cornerDiameter, cornerDiameter);
        if (region == IntPtr.Zero) return;
        if (SetWindowRgn(window, region, true) == 0)
            DeleteObject(region);
    }

    [DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindowNative(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int valueSize);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowRgn(IntPtr window, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

internal sealed class CommandRow(string id, string name, string description, string shortcut) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; } = description;
    private int _searchRank;
    public int SearchRank { get => _searchRank; set { _searchRank = value; Changed(nameof(SearchRank)); } }
    private string _shortcut = shortcut;
    private string _status = "Atalho configurável";
    private Brush _statusBrush = new SolidColorBrush(Color.FromRgb(150, 155, 167));
    private bool _visible = true;
    private string _voicePhrasesDisplay = string.Empty;
    private string _draftShortcut = string.Empty;
    private string _draftVoicePhrases = string.Empty;
    private bool _isEditing;
    private bool _isCustomShortcut;
    private string? _iconDataUrl;
    private string _iconGlyph = "◇";
    private System.Windows.Media.ImageSource? _iconImage = CommandIconService.Image(id);
    public bool IsCustomShortcut { get => _isCustomShortcut; set { _isCustomShortcut = value; Changed(nameof(IsCustomShortcut)); } }
    public string? IconDataUrl
    {
        get => _iconDataUrl;
        set
        {
            _iconDataUrl = value;
            _iconImage = CommandIconService.Image(Id, value);
            Changed(nameof(IconDataUrl));
            Changed(nameof(IconImage));
            Changed(nameof(HasIcon));
        }
    }
    public System.Windows.Media.ImageSource? IconImage => _iconImage;
    public bool HasIcon => _iconImage is not null;
    public string IconGlyph { get => _iconGlyph; set { _iconGlyph = value; Changed(nameof(IconGlyph)); } }
    public string Shortcut { get => _shortcut; set { _shortcut = value; Changed(nameof(Shortcut)); } }
    public string DraftShortcut { get => _draftShortcut; set { _draftShortcut = value; Changed(nameof(DraftShortcut)); } }
    public string DraftVoicePhrases { get => _draftVoicePhrases; set { _draftVoicePhrases = value; Changed(nameof(DraftVoicePhrases)); } }
    public bool IsEditing { get => _isEditing; set { _isEditing = value; Changed(nameof(IsEditing)); } }
    public string Status { get => _status; set { _status = value; Changed(nameof(Status)); } }
    public Brush StatusBrush { get => _statusBrush; set { _statusBrush = value; Changed(nameof(StatusBrush)); } }
    public bool Visible { get => _visible; set { _visible = value; Changed(nameof(Visible)); } }
    public string VoicePhrasesDisplay
    {
        get => _voicePhrasesDisplay;
        set
        {
            _voicePhrasesDisplay = value;
            Changed(nameof(VoicePhrasesDisplay));
            Changed(nameof(HasVoicePhrases));
        }
    }
    public bool HasVoicePhrases => !string.IsNullOrWhiteSpace(_voicePhrasesDisplay);
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal sealed class ShortcutRow(string id, string name, string description, string shortcut, bool enabled)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public string Shortcut { get; set; } = shortcut;
    public bool Enabled { get; set; } = enabled;
    public string Status { get; set; } = "Verificando…";
    public Brush StatusBrush { get; set; } = new SolidColorBrush(Color.FromRgb(150, 155, 167));
}
