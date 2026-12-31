using System.Drawing;
using System.Globalization;

namespace JMD.Core;

public static class WorkflowWindowBoundsPolicy
{
    // Absolute physical pixels in the virtual desktop; negative monitor origins are valid.
    public static bool TryParse(string? value, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        var parts = value?.Split(',');
        if (parts is not { Length: 4 }) return false;
        var numbers = new int[4];
        for (var index = 0; index < numbers.Length; index++)
            if (!int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[index])) return false;
        if (numbers[2] <= 0 || numbers[3] <= 0 ||
            (long)numbers[0] + numbers[2] > int.MaxValue || (long)numbers[1] + numbers[3] > int.MaxValue) return false;
        bounds = new Rectangle(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }
}
