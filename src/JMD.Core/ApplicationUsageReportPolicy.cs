namespace JMD.Core;

public sealed record ApplicationUsageDetailRecord(string ProcessName, string WindowTitle, string BrowserSite, long ActiveSeconds, long Interactions);
public sealed record ApplicationUsageDetailGroup(string Name, long ActiveSeconds, long Interactions, IReadOnlyList<string> Contexts);
public sealed record ApplicationAudioDetailRecord(string ProcessName, string Direction, DateTime StartedAt, DateTime EndedAt, long ActiveSeconds);
public sealed record ApplicationAudioContextRecord(string ProcessName, string WindowTitle, string BrowserSite, DateTime StartedAt, DateTime EndedAt);
public sealed record ApplicationAudioDetailGroup(string Name, long ActiveSeconds, IReadOnlyList<string> Directions, IReadOnlyList<string> Contexts);

public static class ApplicationUsageReportPolicy
{
    public static (DateTime Start, DateTime End) Zoom(DateTime start, DateTime end, double selectionStart, double selectionEnd)
    {
        if (end <= start) throw new ArgumentOutOfRangeException(nameof(end));
        var rangeTicks = (end - start).Ticks;
        var from = Math.Clamp(selectionStart, 0, 1);
        var to = Math.Clamp(selectionEnd, 0, 1);
        if (to <= from) throw new ArgumentException("A seleção precisa ter duração positiva.");
        return (start.AddTicks((long)(rangeTicks * from)), start.AddTicks((long)(rangeTicks * to)));
    }

    public static (DateTime Start, DateTime End) Shift(DateTime start, DateTime end, int direction)
    {
        if (end <= start) throw new ArgumentOutOfRangeException(nameof(end));
        if (direction == 0) return (start, end);
        var offset = (end - start).Ticks * Math.Sign(direction);
        return (start.AddTicks(offset), end.AddTicks(offset));
    }

    public static (DateTime Start, DateTime End) ExpandAtBoundary(DateTime start, DateTime end, bool earlier, double overshoot)
    {
        if (end <= start) throw new ArgumentOutOfRangeException(nameof(end));
        if (overshoot <= 0) return (start, end);
        var factor = Math.Pow(1 + overshoot * 2, 2) - 1;
        var extension = (long)((end - start).Ticks * factor);
        return earlier ? (start.AddTicks(-extension), end) : (start, end.AddTicks(extension));
    }

    public static (string Name, string Context) GetDetailedIdentity(string processName, string? windowTitle, string? browserSite)
    {
        processName = string.IsNullOrWhiteSpace(processName) ? "Aplicativo desconhecido" : processName.Trim();
        var title = (windowTitle ?? string.Empty).Trim();
        var site = (browserSite ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
        if (site.Length > 0)
        {
            var name = site switch
            {
                "chat.google.com" => "Google Chat",
                "mail.google.com" => "Gmail",
                "meet.google.com" => "Google Meet",
                "drive.google.com" => "Google Drive",
                "docs.google.com" => "Google Docs",
                "calendar.google.com" => "Google Calendar",
                _ => site.StartsWith("www.", StringComparison.Ordinal) ? site[4..] : site
            };
            return (name, $"Navegador: {processName} · {site}");
        }

        var suffix = processName.ToLowerInvariant() switch
        {
            "chrome" => " - Google Chrome",
            "msedge" => " - Microsoft Edge",
            "firefox" => " - Mozilla Firefox",
            "brave" => " - Brave",
            _ => string.Empty
        };
        if (suffix.Length > 0 && title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) title = title[..^suffix.Length].Trim();
        if (suffix.Length > 0)
        {
            var separator = title.LastIndexOf(" - ", StringComparison.Ordinal);
            if (separator > 0) title = title[..separator].Trim();
        }
        return string.IsNullOrWhiteSpace(title)
            ? (processName, string.Empty)
            : (title, suffix.Length == 0 ? $"Janela: {title}" : $"Navegador: {processName} · título da janela: {windowTitle}");
    }

    public static bool IsDetailsVisible(bool detailsMode) => detailsMode;

    public static bool IsMouseScrollMessage(int message) => message is 0x020A or 0x020E;

    public static IReadOnlyList<ApplicationUsageDetailGroup> GroupDetails(IEnumerable<ApplicationUsageDetailRecord> records)
        => records
            .Select(record => (Record: record, Identity: GetDetailedIdentity(record.ProcessName, record.WindowTitle, record.BrowserSite)))
            .GroupBy(item => item.Identity.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ApplicationUsageDetailGroup(
                group.Key,
                group.Sum(item => item.Record.ActiveSeconds),
                group.Sum(item => item.Record.Interactions),
                group.Select(item => item.Identity.Context).Where(context => !string.IsNullOrWhiteSpace(context))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(context => context, StringComparer.OrdinalIgnoreCase).ToArray()))
            .OrderByDescending(group => group.ActiveSeconds)
            .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static IReadOnlyList<ApplicationAudioDetailGroup> GroupAudioDetails(IEnumerable<ApplicationAudioDetailRecord> audio,
        IEnumerable<ApplicationAudioContextRecord> contexts)
    {
        var contextList = contexts.ToArray();
        var portions = new List<(string Name, string Direction, long Seconds, string Context)>();
        foreach (var item in audio)
        {
            // Focused window context is useful for distinguishing browser tabs, but must never
            // rename an audio session to whichever unrelated application happened to be focused.
            var isBrowser = IsBrowserProcess(item.ProcessName);
            var overlaps = isBrowser
                ? contextList.Where(context => string.Equals(context.ProcessName, item.ProcessName, StringComparison.OrdinalIgnoreCase))
                .Select(context => (Context: context, Start: context.StartedAt > item.StartedAt ? context.StartedAt : item.StartedAt,
                    End: context.EndedAt < item.EndedAt ? context.EndedAt : item.EndedAt))
                .Where(overlap => overlap.End > overlap.Start).ToArray()
                : [];
            var totalTicks = overlaps.Sum(overlap => (overlap.End - overlap.Start).Ticks);
            if (totalTicks <= 0)
            {
                var identity = GetDetailedIdentity(item.ProcessName, null, null);
                portions.Add((identity.Name, item.Direction, item.ActiveSeconds, identity.Context));
                continue;
            }
            long allocated = 0;
            for (var index = 0; index < overlaps.Length; index++)
            {
                var overlap = overlaps[index];
                var seconds = index == overlaps.Length - 1 ? Math.Max(0, item.ActiveSeconds - allocated)
                    : (long)Math.Floor(item.ActiveSeconds * (double)(overlap.End - overlap.Start).Ticks / totalTicks);
                allocated += seconds;
                var identity = GetDetailedIdentity(item.ProcessName, overlap.Context.WindowTitle, overlap.Context.BrowserSite);
                portions.Add((identity.Name, item.Direction, seconds, identity.Context));
            }
        }
        return portions.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ApplicationAudioDetailGroup(group.Key, group.Sum(item => item.Seconds),
                group.Select(item => item.Direction).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray(),
                group.Select(item => item.Context).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray()))
            .OrderByDescending(group => group.ActiveSeconds).ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsBrowserProcess(string processName) => processName.Trim().ToLowerInvariant() is
        "chrome" or "msedge" or "firefox" or "brave" or "opera" or "vivaldi";
}
