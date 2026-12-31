using System.Globalization;
using System.Text.RegularExpressions;

namespace JMD.Core;

public sealed record WorkflowExample(string Name, string Description, IReadOnlyList<CustomWorkflowStep> Steps);
public sealed record WorkflowComponentOption(string Name, string Id, IReadOnlyList<string> Inputs);

public static class WorkflowEditingPolicy
{
    public static IReadOnlyList<string> Inputs(IEnumerable<CustomWorkflowStep> steps)
    {
        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var loopScopes = new Stack<HashSet<string>>();
        foreach (var step in steps.Where(step => !step.Disabled))
        {
            var templates = new[] { step.RecordedLiteral && step.Action == "Type" ? "" : step.Value,
                step.RecordedLiteral ? "" : step.DisplayText, step.InputMappings, step.ExpectedControlValue, step.ReadyControl };
            foreach (var name in templates.SelectMany(value => Regex.Matches(value, @"\{\{([A-Za-z][A-Za-z0-9_]{0,39})\}\}").Select(match => match.Groups[1].Value)))
                if (!available.Contains(name) && !WorkflowSpeechTemplatePolicy.IsBuiltInVariable(name)) required.Add(name);
            if (step.Action is "Repeat" or "ForEach") loopScopes.Push(new HashSet<string>(available, StringComparer.OrdinalIgnoreCase));
            if (step.Action is "ReadScreenText" or "SetVariable" or "PromptVariable" or "ReadControl" or "ListenVoice" or "ForEach") available.Add(step.VariableName);
            if (step.Action == "CallWorkflow" && WorkflowCallMappingPolicy.TryParse(step.OutputMappings, out var mappings))
                foreach (var mapping in mappings) available.Add(mapping.Target);
            if (step.Action == "EndLoop" && loopScopes.TryPop(out var prior)) available = prior;
        }
        return required.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static List<CustomWorkflowStep> Duplicate(IEnumerable<CustomWorkflowStep> source)
    {
        var copies = source.Select(step => step.Clone()).ToList();
        var ids = copies.ToDictionary(step => step.Id, _ => Guid.NewGuid().ToString("N"));
        foreach (var step in copies)
        {
            step.Id = ids[step.Id];
            step.TrueTargetStepId = Remap(step.TrueTargetStepId);
            step.FalseTargetStepId = Remap(step.FalseTargetStepId);
            step.JumpTargetStepId = Remap(step.JumpTargetStepId);
        }
        return copies;
        string Remap(string id) => ids.GetValueOrDefault(id, id);
    }

    public static string Summary(CustomWorkflowStep step)
    {
        var action = WorkflowStudioPolicy.Label(step.Action);
        var value = step.Action is "ResizeWindow" or "PrepareWindow" ? $"{step.Value} · {step.WindowBounds}"
            : step.Action == "ForEach" ? $"{step.VariableName} em {step.Value}"
            : step.Action is "MaximizeWindow" or "PositionWindow" && step.Value.Length == 0 ? "janela atual" : step.Value;
        if (step.Action == "Click") value = $"{step.MouseAction} · posição {value}";
        if (step.Action == "ClickControl") value = $"controle {value}";
        return $"{(step.Disabled ? "[Desativada] " : "")}{(step.Label.Length > 0 ? step.Label : action)} · {value}".Replace('\r', ' ').Replace('\n', ' ');
    }

    public static bool TryLoopPairs(IReadOnlyList<CustomWorkflowStep> steps, out Dictionary<int, int> pairs, out string error)
    {
        pairs = []; error = "";
        var stack = new Stack<int>();
        var scopes = new string[steps.Count];
        for (var i = 0; i < steps.Count; i++)
        {
            scopes[i] = string.Join(",", stack.Reverse());
            if (steps[i].Disabled) continue;
            if (steps[i].Action is "Repeat" or "ForEach") stack.Push(i);
            else if (steps[i].Action == "EndLoop")
            {
                if (!stack.TryPop(out var start)) { error = $"Etapa {i + 1}: fim de repetição sem início."; return false; }
                pairs[start] = i; pairs[i] = start;
            }
        }
        if (stack.Count > 0) { error = $"Etapa {stack.Peek() + 1}: adicione Fim da repetição."; return false; }
        // Forward branches may not jump into or out of a loop's body.
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].Disabled) continue;
            var targets = steps[i].Action == "Jump" ? new[] { steps[i].JumpTargetStepId }
                : steps[i].Action is "IfControl" or "IfVariable" && steps[i].UseExplicitControlTargets
                    ? new[] { steps[i].TrueTargetStepId, steps[i].FalseTargetStepId } : [];
            foreach (var target in targets.Where(target => target.Length > 0))
            {
                var destination = Enumerable.Range(0, steps.Count).FirstOrDefault(index => steps[index].Id == target, -1);
                if (destination >= 0 && scopes[destination] != scopes[i]) { error = "Conexões não podem atravessar os limites de uma repetição."; return false; }
            }
            if (steps[i].Action is "IfControl" or "IfVariable" && !steps[i].UseExplicitControlTargets)
            {
                var destination = Math.Min(steps.Count, i + steps[i].SkipStepsWhenFalse + 1);
                var destinationScope = destination == steps.Count ? "" : scopes[destination];
                if (destinationScope != scopes[i]) { error = "Uma condição não pode pular os limites de uma repetição."; return false; }
            }
        }
        return true;
    }

    public static IReadOnlyList<WorkflowExample> Examples { get; } =
    [
        new("Digitar nome e e-mail", "Recebe {{nome}} e {{email}}. Digita o nome, pressiona Tab e digita o e-mail.",
            [new() { Action = "Type", Value = "{{nome}}" }, new() { Action = "Key", Value = "Tab" }, new() { Action = "Type", Value = "{{email}}" }]),
        new("Excel · próxima linha, primeira coluna", "Pressiona Home para ir à coluna A e seta para baixo para avançar uma linha.",
            [new() { Action = "Key", Value = "Home" }, new() { Action = "Key", Value = "Down" }]),
        new("VS Code · alternar terminal", "Atalho OEM da tecla de aspas no teclado ABNT2. Confira o atalho configurado no seu VS Code.",
            [new() { Action = "Shortcut", Value = "Ctrl+Oem3" }]),
        new("Copiar e colar", "Copia a seleção e cola na posição escolhida com Tab.",
            [new() { Action = "Shortcut", Value = "Ctrl+C" }, new() { Action = "Key", Value = "Tab" }, new() { Action = "PasteClipboard" }]),
        new("Preencher uma lista", "Para cada linha de {{lista}}, digita {{item}} e pressiona Enter.",
            [new() { Action = "ForEach", Value = "{{lista}}", VariableName = "item" }, new() { Action = "Type", Value = "{{item}}" },
                new() { Action = "Key", Value = "Enter" }, new() { Action = "EndLoop" }]),
        new("Repetir uma sequência", "Executa o bloco três vezes. Adicione ações entre Repetir e Fim da repetição.",
            [new() { Action = "Repeat", Value = "3" }, new() { Action = "Key", Value = "Tab" }, new() { Action = "EndLoop" }]),
        new("Preparar Bloco de Notas", "Aguarda o Bloco de Notas e maximiza sua janela.",
            [new() { Action = "WaitWindow", Value = "process:notepad" }, new() { Action = "MaximizeWindow" }])
    ];
}
