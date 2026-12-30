namespace JMD.Core;

public sealed record WorkflowKeyTransition(ushort Key, bool IsKeyUp);

public static class WorkflowShortcutPolicy
{
    public static IReadOnlyList<WorkflowKeyTransition> CreateInputs(ShortcutBinding binding)
    {
        if (binding.VirtualKey is <= 0 or > 255) return [];
        var modifiers = new List<ushort>();
        if (binding.Modifiers.HasFlag(ShortcutModifiers.Control)) modifiers.Add(0x11);
        if (binding.Modifiers.HasFlag(ShortcutModifiers.Alt)) modifiers.Add(0x12);
        if (binding.Modifiers.HasFlag(ShortcutModifiers.Shift)) modifiers.Add(0x10);
        if (binding.Modifiers.HasFlag(ShortcutModifiers.Windows)) modifiers.Add(0x5B);
        return modifiers.Select(key => new WorkflowKeyTransition(key, false))
            .Append(new((ushort)binding.VirtualKey, false)).Append(new((ushort)binding.VirtualKey, true))
            .Concat(modifiers.AsEnumerable().Reverse().Select(key => new WorkflowKeyTransition(key, true))).ToArray();
    }
}
