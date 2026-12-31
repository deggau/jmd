using System.Drawing;

namespace JMD.Core;

public sealed class ApplicationToolboxButton
{
    public string CommandId { get; set; } = "";
    public string Label { get; set; } = "";
    public ApplicationToolboxButton Clone() => new() { CommandId = CommandId, Label = Label };
}

public sealed class ApplicationToolboxProfile
{
    public string ApplicationKey { get; set; } = "";
    public string ApplicationName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public double AnchorX { get; set; } = 1;
    public double AnchorY { get; set; } = .25;
    public bool Vertical { get; set; } = true;
    public bool ShowLabels { get; set; }
    public double ButtonScale { get; set; } = 1;
    public double MaximumWidth { get; set; } = 650;
    public double MaximumHeight { get; set; } = 500;
    public string BackgroundColor { get; set; } = DefaultBackgroundColor;
    public const string DefaultBackgroundColor = "#1D2129";
    public List<ApplicationToolboxButton> Buttons { get; set; } = [];
    public ApplicationToolboxProfile Clone() => new()
    {
        ApplicationKey = ApplicationKey, ApplicationName = ApplicationName, Enabled = Enabled,
        AnchorX = AnchorX, AnchorY = AnchorY, Vertical = Vertical, ShowLabels = ShowLabels,
        ButtonScale = ButtonScale, MaximumWidth = MaximumWidth, MaximumHeight = MaximumHeight, BackgroundColor = BackgroundColor,
        Buttons = Buttons.Select(button => button.Clone()).ToList()
    };
}

public static class ApplicationToolboxPolicy
{
    public const int MaximumButtons = 40;

    public static string ApplicationKey(string? executablePath, string? processName)
    {
        var path = executablePath?.Trim().Replace('/', '\\');
        return !string.IsNullOrWhiteSpace(path) ? "exe:" + path.ToLowerInvariant()
            : !string.IsNullOrWhiteSpace(processName) ? "process:" + processName.Trim().ToLowerInvariant() : "";
    }

    public static bool Matches(string? scope, string? applicationKey)
        => string.IsNullOrWhiteSpace(scope) || !string.IsNullOrWhiteSpace(applicationKey) && scope.Equals(applicationKey, StringComparison.OrdinalIgnoreCase);

    public static bool ShouldShow(ApplicationToolboxProfile? profile, string? foregroundKey, bool suppressed, bool visibleWindow)
        => profile is { Enabled: true } && visibleWindow && !suppressed &&
           !string.IsNullOrWhiteSpace(profile.ApplicationKey) && profile.ApplicationKey.Equals(foregroundKey, StringComparison.OrdinalIgnoreCase);

    public static Point Position(Rectangle window, Rectangle workingArea, Size toolbox, double anchorX, double anchorY)
    {
        var area = Rectangle.Intersect(window, workingArea);
        if (area.Width <= 0 || area.Height <= 0) area = workingArea;
        var margin = Math.Min(8, Math.Max(0, Math.Min(area.Width - toolbox.Width, area.Height - toolbox.Height) / 2));
        var left = area.Left + margin; var top = area.Top + margin;
        var width = Math.Max(0, area.Width - toolbox.Width - margin * 2);
        var height = Math.Max(0, area.Height - toolbox.Height - margin * 2);
        var x = left + (int)Math.Round(Normalize(anchorX) * width);
        var y = top + (int)Math.Round(Normalize(anchorY) * height);
        return new Point(Math.Clamp(x, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - toolbox.Width)),
            Math.Clamp(y, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - toolbox.Height)));
    }

    public static (double X, double Y) CaptureAnchor(Rectangle window, Rectangle workingArea, Rectangle toolbox)
    {
        var origin = Position(window, workingArea, toolbox.Size, 0, 0);
        var far = Position(window, workingArea, toolbox.Size, 1, 1);
        return (far.X == origin.X ? 0 : Normalize((double)(toolbox.X - origin.X) / (far.X - origin.X)),
            far.Y == origin.Y ? 0 : Normalize((double)(toolbox.Y - origin.Y) / (far.Y - origin.Y)));
    }

    public static void NormalizeProfile(ApplicationToolboxProfile profile)
    {
        profile.ButtonScale = NormalizeScale(profile.ButtonScale);
        profile.MaximumWidth = double.IsFinite(profile.MaximumWidth) ? Math.Clamp(profile.MaximumWidth, 100, 1200) : 650;
        profile.MaximumHeight = double.IsFinite(profile.MaximumHeight) ? Math.Clamp(profile.MaximumHeight, 100, 1000) : 500;
        profile.BackgroundColor = NormalizeColor(profile.BackgroundColor);
        profile.AnchorX = Normalize(profile.AnchorX); profile.AnchorY = Normalize(profile.AnchorY);
        profile.Buttons = (profile.Buttons ?? []).Where(button => button is not null && !string.IsNullOrWhiteSpace(button.CommandId))
            .DistinctBy(button => button.CommandId, StringComparer.Ordinal).Take(MaximumButtons)
            .Select(button => new ApplicationToolboxButton { CommandId = button.CommandId, Label = button.Label ?? "" }).ToList();
    }
    public static double NormalizeScale(double value) => double.IsFinite(value) ? Math.Clamp(value, .6, 2) : 1;
    public static string NormalizeColor(string? value)
        => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit)
            ? value.ToUpperInvariant() : ApplicationToolboxProfile.DefaultBackgroundColor;
    private static double Normalize(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
