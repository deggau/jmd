using JMD.Core;
using JMD.Windows;

namespace JMD.App;

public partial class MainWindow
{
    private ApplicationToolboxController? _applicationToolbox;
    private bool _toolboxConfigurationOpen;

    private void InitializeApplicationToolbox()
    {
        _applicationToolbox = new ApplicationToolboxController(() => _settings.ApplicationToolboxes, SaveApplicationToolbox,
            ToolboxCommands,
            async (id, target) =>
            {
                var current = ApplicationWindowReader.ReadForeground();
                if (current?.Handle != target.Handle) return;
                if (!WorkflowWindowAutomation.Activate(target.Handle)) throw new InvalidOperationException("Não foi possível ativar a janela de destino.");
                await HandleHotkeyAsync(id, targetWindow: target.Handle);
            },
            async (target, restrict) =>
            {
                _previousWindow = target.Handle;
                HideToBackground();
                if (!WorkflowWindowAutomation.Activate(target.Handle)) throw new InvalidOperationException("A janela do aplicativo não está mais disponível.");
                var saved = await EditCustomShortcutAsync(applicationKey: restrict ? target.ApplicationKey : "",
                    applicationName: target.ApplicationName, sourceWindow: target.Handle);
                return saved?.Id;
            },
            () => _closingForExit || _showingDialog || _workflowRecording || _hotkeysPausedForSettings || _hotkeysPausedForSearch || _conversionRunning,
            message => Notify("Toolbox do aplicativo", message, false, forceJmdNotification: true), window =>
            {
                if (window is ApplicationToolboxSettingsWindow) window.Owner = this;
                PrepareWindowForCaptureExclusion(window);
            });
        _applicationToolbox.ConfigurationChanged += open =>
        {
            _toolboxConfigurationOpen = open;
            RegisterConfiguredShortcuts(resetRegistrations: true, reportCustomFailures: false);
        };
        _applicationToolbox.ForegroundApplicationChanged += () =>
        {
            if (!_closingForExit) RegisterConfiguredShortcuts(reportCustomFailures: false);
        };
    }

    private IReadOnlyList<ToolboxCommandOption> ToolboxCommands(ApplicationWindowContext context)
        => _commands.Where(command => command.Id is not ("applicationToolbox" or "workflowStudio" or "createCustomShortcut"))
            .Where(command => _settings.CustomShortcuts.FirstOrDefault(workflow => workflow.Id == command.Id) is not { } workflow ||
                ApplicationToolboxPolicy.Matches(workflow.ApplicationKey, context.ApplicationKey))
            .Select(command => new ToolboxCommandOption(command.Id, command.Name, command.Description, command.IconDataUrl,
                !_settings.DisabledCommands.Contains(command.Id)))
            .OrderBy(command => command.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private void SaveApplicationToolbox(ApplicationToolboxProfile draft)
    {
        var copy = draft.Clone(); ApplicationToolboxPolicy.NormalizeProfile(copy);
        var index = _settings.ApplicationToolboxes.FindIndex(profile => profile.ApplicationKey.Equals(copy.ApplicationKey, StringComparison.OrdinalIgnoreCase));
        var previous = index < 0 ? null : _settings.ApplicationToolboxes[index];
        if (index < 0) _settings.ApplicationToolboxes.Add(copy); else _settings.ApplicationToolboxes[index] = copy;
        try { _settingsStore.Save(_settings); }
        catch
        {
            if (index < 0) _settings.ApplicationToolboxes.Remove(copy); else _settings.ApplicationToolboxes[index] = previous!;
            throw;
        }
    }

    private bool IsWorkflowAvailableForWindow(CustomShortcutEntry workflow, IntPtr target)
        => string.IsNullOrWhiteSpace(workflow.ApplicationKey) ||
           ApplicationToolboxPolicy.Matches(workflow.ApplicationKey, ApplicationWindowReader.Read(target)?.ApplicationKey);
}
