using JMD.Core;

namespace JMD.App;

public partial class MainWindow
{
    private WorkflowComponentOption SaveWorkflowComponent(string name, List<CustomWorkflowStep> steps)
    {
        if (string.IsNullOrWhiteSpace(name) || steps.Count == 0) throw new InvalidOperationException("Informe um nome e ao menos uma etapa.");
        if (_settings.CustomShortcuts.Any(workflow => workflow.IsComponent && workflow.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Já existe um componente com este nome. Edite o componente existente ou escolha outro nome.");
        var error = ValidateWorkflowSteps(steps, name, "", [], null);
        if (error is not null) throw new InvalidOperationException(error);
        var entry = new CustomShortcutEntry { Name = name, IsComponent = true, Steps = steps };
        _settings.CustomShortcuts.Add(entry);
        try { _settingsStore.Save(_settings); }
        catch { _settings.CustomShortcuts.Remove(entry); throw; }
        _commands.Add(new CommandRow(entry.Id, entry.Name, "Componente reutilizável", "Sem atalho") { IsCustomShortcut = true });
        _commandView?.Refresh();
        return new(name, entry.Id, WorkflowEditingPolicy.Inputs(steps));
    }
}
