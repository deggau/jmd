using System.Globalization;

namespace JMD.Core;

public sealed class WorkflowLoopState
{
    private sealed class Frame(int start, int end, string[] items, string variable, Dictionary<string, string> variables)
    {
        public int Start = start, End = end, Index;
        public string[] Items = items;
        public string Variable = variable;
        public bool HadValue = variables.TryGetValue(variable, out _);
        public string? OldValue = variables.GetValueOrDefault(variable);
    }
    private readonly Stack<Frame> _frames = new();
    public const int MaximumIterations = 10000;

    // Returns the next index to execute (the caller stores index - 1 in a for loop).
    public int Begin(CustomWorkflowStep step, int start, int end, string expandedValue, Dictionary<string, string> variables)
    {
        string[] items;
        if (step.Action == "Repeat")
        {
            if (!int.TryParse(expandedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count is < 0 or > MaximumIterations)
                throw new InvalidOperationException($"A repetição deve ficar entre 0 e {MaximumIterations} vezes.");
            items = Enumerable.Repeat("", count).ToArray();
        }
        else
        {
            items = expandedValue.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (items.Length > MaximumIterations) throw new InvalidOperationException($"A lista excedeu {MaximumIterations} linhas.");
            if (string.IsNullOrWhiteSpace(step.VariableName)) throw new InvalidOperationException("Informe a variável do item da lista.");
        }
        if (items.Length == 0) return end + 1;
        var frame = new Frame(start, end, items, step.Action == "ForEach" ? step.VariableName : "", variables);
        _frames.Push(frame);
        if (frame.Variable.Length > 0) variables[frame.Variable] = frame.Items[0];
        return start + 1;
    }

    public int End(int index, Dictionary<string, string> variables)
    {
        if (!_frames.TryPeek(out var frame) || frame.End != index) throw new InvalidOperationException("Fim de repetição sem bloco ativo.");
        if (++frame.Index < frame.Items.Length)
        {
            if (frame.Variable.Length > 0) variables[frame.Variable] = frame.Items[frame.Index];
            return frame.Start + 1;
        }
        _frames.Pop();
        if (frame.Variable.Length > 0)
        {
            if (frame.HadValue) variables[frame.Variable] = frame.OldValue!;
            else variables.Remove(frame.Variable);
        }
        return index + 1;
    }
}
