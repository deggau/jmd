using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JMD.Core;

public enum AppPage
{
    Palette,
    ShortcutSettings,
    History,
    About,
    JeySettings
}

public sealed class AppNavigationState
{
    public AppPage CurrentPage { get; private set; } = AppPage.Palette;
    public bool IsEditingShortcuts => CurrentPage == AppPage.ShortcutSettings;

    public void ShowPalette() => CurrentPage = AppPage.Palette;
    public void ShowShortcutSettings() => CurrentPage = AppPage.ShortcutSettings;
    public void ShowHistory() => CurrentPage = AppPage.History;
    public void ShowAbout() => CurrentPage = AppPage.About;
    public void ShowJeySettings() => CurrentPage = AppPage.JeySettings;
}

public static class VoiceCommandNavigationPolicy
{
    public static bool OpensAboutPage(string commandId)
        => commandId is "about" or "checkUpdates";
}

public static class TodoTaskWindowFocusPolicy
{
    public static bool ShouldActivateWindow(bool isVisible, bool isActive)
        => isVisible && !isActive;
}

public sealed record TodoTaskDateFilter(DateTime? StartDate = null, DateTime? EndDate = null, DateTime? RangeAnchor = null)
{
    public bool HasSelection => StartDate is not null;
}

public static class TodoTaskDateFilterPolicy
{
    public static int GetWeekdayColumn(DayOfWeek dayOfWeek) => (int)dayOfWeek;

    public static TodoTaskDateFilter SelectDay(TodoTaskDateFilter current, DateTime date, bool extendRange)
    {
        date = date.Date;
        if (extendRange && current.RangeAnchor is { } anchor)
        {
            var first = anchor.Date <= date ? anchor.Date : date;
            var last = anchor.Date <= date ? date : anchor.Date;
            return new TodoTaskDateFilter(first, last);
        }

        if (!extendRange && current.StartDate?.Date == date &&
            (current.EndDate is null || current.EndDate.Value.Date == date))
            return new TodoTaskDateFilter();

        return new TodoTaskDateFilter(date, RangeAnchor: date);
    }

    public static (DateTime StartDate, DateTime EndDate) Resolve(TodoTaskDateFilter filter, DateTime month)
    {
        var monthStart = new DateTime(month.Year, month.Month, 1);
        var start = filter.StartDate?.Date ?? monthStart;
        var end = filter.EndDate?.Date ?? (filter.StartDate?.Date ?? monthStart.AddMonths(1).AddDays(-1));
        return (start, end);
    }

    public static bool Contains(TodoTaskDateFilter filter, DateTime date)
        => filter.StartDate is { } start && date.Date >= start.Date && date.Date <= (filter.EndDate ?? start).Date;
}

public static class SnippetPickerFocusPolicy
{
    public static bool ShouldActivateWindow(bool isVisible, bool isActive)
        => isVisible && !isActive;
}

public static class AppStartupOptions
{
    public const string OpenSettingsArgument = "--settings";
    public const string UpdateArgument = "--update";

    // Chromium passes the calling extension origin, not custom manifest arguments.
    // Route these launches before the single-instance logic can activate the UI.
    public static bool StartsNativeMessaging(IEnumerable<string> arguments)
        => arguments.FirstOrDefault() is { } argument && (
            string.Equals(argument, "--native-messaging", StringComparison.OrdinalIgnoreCase) ||
            argument.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase));

    public static bool StartsInShortcutSettings(IEnumerable<string> arguments)
        => arguments.Any(argument => string.Equals(argument, OpenSettingsArgument, StringComparison.OrdinalIgnoreCase));

    public static bool StartsUpdate(IEnumerable<string> arguments)
        => arguments.Any(argument => string.Equals(argument, UpdateArgument, StringComparison.OrdinalIgnoreCase));
}

public sealed record JmdCommandLineRequest(string Operation, string Query = "", int? Index = null, bool Verbose = false);

public static class JmdCommandLinePolicy
{
    public static int ResolveSelectedIndex(string operation, int? oneBasedIndex)
        => string.Equals(operation, "run", StringComparison.OrdinalIgnoreCase)
            ? oneBasedIndex.GetValueOrDefault() - 1
            : 0;

    public static bool IsValidSelectedIndex(int selectedIndex, int resultCount)
        => selectedIndex >= 0 && selectedIndex < resultCount;

    public static JmdCommandLineRequest Parse(IEnumerable<string> arguments)
    {
        var args = arguments.ToArray();
        if (args.Length == 0 || args.Any(argument =>
                argument.Equals("-help", StringComparison.OrdinalIgnoreCase) ||
                argument.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                argument.Equals("-h", StringComparison.OrdinalIgnoreCase)))
            return new JmdCommandLineRequest("help");
        if (args[0].Equals("-ls", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--ls", StringComparison.OrdinalIgnoreCase))
            return args.Length == 1
                ? new JmdCommandLineRequest("list")
                : args.Length == 2 && args[1].Equals("--verbose", StringComparison.OrdinalIgnoreCase)
                    ? new JmdCommandLineRequest("list", Verbose: true)
                    : new JmdCommandLineRequest("invalid", "Use -ls [--verbose].");
        if (args[0].Equals("-search", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--search", StringComparison.OrdinalIgnoreCase) || args[0].Equals("-s", StringComparison.OrdinalIgnoreCase))
        {
            var searchArguments = args.Skip(1).ToArray();
            var verbose = searchArguments.Any(argument => argument.Equals("--verbose", StringComparison.OrdinalIgnoreCase));
            var query = string.Join(' ', searchArguments.Where(argument => !argument.Equals("--verbose", StringComparison.OrdinalIgnoreCase)));
            return new JmdCommandLineRequest("search", query, Verbose: verbose);
        }
        if (args[0].Equals("-run", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--run", StringComparison.OrdinalIgnoreCase))
            return args.Length >= 2 && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index > 0
                ? new JmdCommandLineRequest("run", string.Join(' ', args.Skip(2)), index)
                : new JmdCommandLineRequest("invalid", "Use -run <número> [texto da busca].");
        if (args[0].Equals("-complete", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--complete", StringComparison.OrdinalIgnoreCase))
            return new JmdCommandLineRequest("complete", string.Join(' ', args.Skip(1)));
        if (args.Length == 1 && (args[0].Equals("-install-completion", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--install-completion", StringComparison.OrdinalIgnoreCase)))
            return new JmdCommandLineRequest("installCompletion");
        if (args.Length == 1 && (args[0].Equals("-uninstall-completion", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--uninstall-completion", StringComparison.OrdinalIgnoreCase)))
            return new JmdCommandLineRequest("uninstallCompletion");
        return new JmdCommandLineRequest("execute", string.Join(' ', args));
    }
}

public static class ShortcutDefaults
{
    public static string ForCommand(string commandId) => commandId switch
    {
        "palette" => "Alt+J",
        "applicationToolbox" => "Ctrl+Alt+U",
        "clipboard" => "Ctrl+Shift+I",
        "selection" => "Ctrl+Alt+I",
        "upperCase" => "Ctrl+Shift+U",
        "lowerCase" => "Ctrl+Shift+L",
        "titleCase" => "Ctrl+Shift+T",
        "jsonPretty" => "Ctrl+Alt+B",
        "jsonCompact" => "Alt+Shift+B",
        "snippets" => "Ctrl+Shift+Y",
        "saveSnippet" => "Ctrl+Alt+Shift+Y",
        "draftSave" => "Ctrl+Shift+Up",
        "draftRestore" => "Ctrl+Shift+Down",
        "repeatNotification" => "Ctrl+Shift+N",
        "searchFiles" => "Ctrl+Alt+L",
        "copyExplorerPaths" => "Ctrl+.",
        "applicationUsageReport" => "Ctrl+Alt+H",
        "screenShare" => "Ctrl+Alt+Shift+V",
        "desktopScreenShare" => "Ctrl+Alt+Shift+D",
        "disableJmdForApp" => "Ctrl+Alt+0",
        "enableJmdForApp" => "Ctrl+Alt+1",
        "hibernate" => "Ctrl+Alt+Shift+H",
        "suspend" => "Ctrl+Alt+Shift+S",
        "lock" => "Ctrl+Alt+Shift+L",
        _ => throw new ArgumentOutOfRangeException(nameof(commandId), commandId, "Comando desconhecido.")
    };

    public static void MigratePreviousDefaults(IDictionary<string, string> shortcuts)
    {
        if (shortcuts.TryGetValue("draftSave", out var draftSave) && draftSave == "Shift+Up")
            shortcuts["draftSave"] = ForCommand("draftSave");
        if (shortcuts.TryGetValue("draftRestore", out var draftRestore) && draftRestore == "Shift+Down")
            shortcuts["draftRestore"] = ForCommand("draftRestore");

        if (shortcuts.TryGetValue("palette", out var palette) && palette == "Win+J")
            shortcuts["palette"] = ForCommand("palette");

        if (shortcuts.TryGetValue("clipboard", out var clipboard) &&
            shortcuts.TryGetValue("selection", out var selection) &&
            clipboard == "Ctrl+Alt+I" && selection == "Ctrl+Shift+I")
        {
            shortcuts["clipboard"] = ForCommand("clipboard");
            shortcuts["selection"] = ForCommand("selection");
        }
    }
}

public enum SystemPowerAction
{
    Hibernate,
    Suspend,
    Lock
}

public sealed record SystemPowerCommandDefinition(
    string Id,
    string Name,
    string Description,
    SystemPowerAction Action,
    IReadOnlyList<string> VoicePhrases);

public static class SystemPowerCommandCatalog
{
    public static IReadOnlyList<SystemPowerCommandDefinition> All { get; } =
    [
        new("hibernate", "Hibernar computador", "Salva a sessão e hiberna o computador.", SystemPowerAction.Hibernate, ["hibernar", "hibernar computador"]),
        new("suspend", "Suspender computador", "Coloca o computador em suspensão.", SystemPowerAction.Suspend, ["suspender", "suspender computador"]),
        new("lock", "Bloquear computador", "Bloqueia a sessão do Windows.", SystemPowerAction.Lock, ["bloquear", "bloquear computador"])
    ];

    public static bool TryGet(string commandId, out SystemPowerCommandDefinition command)
    {
        command = All.FirstOrDefault(item => string.Equals(item.Id, commandId, StringComparison.Ordinal))!;
        return command is not null;
    }

    public static bool TryGetAction(string commandId, out SystemPowerAction action)
    {
        if (TryGet(commandId, out var command))
        {
            action = command.Action;
            return true;
        }
        action = default;
        return false;
    }
}

public static class TextCaseTransform
{
    private static readonly HashSet<string> PortuguesePrepositions = new(StringComparer.CurrentCultureIgnoreCase)
    {
        "a", "as", "ao", "aos", "à", "às", "com", "da", "das", "de", "do", "dos", "e", "em", "no", "na", "nas", "nos",
        "o", "os", "ou", "para", "pela", "pelas", "pelo", "pelos", "por", "sem", "sob", "sobre", "num", "nuns", "numa", "numas"
    };

    public static string Upper(string input) => input.ToUpper(CultureInfo.CurrentCulture);
    public static string Lower(string input) => input.ToLower(CultureInfo.CurrentCulture);

    public static string Title(string input)
    {
        var wordIndex = 0;
        return Regex.Replace(input.ToLower(CultureInfo.CurrentCulture), @"[\p{L}\p{M}]+", match =>
        {
            var word = match.Value;
            var capitalize = wordIndex++ == 0 || !PortuguesePrepositions.Contains(word);
            return capitalize ? CultureInfo.CurrentCulture.TextInfo.ToUpper(word[..1]) + word[1..] : word;
        });
    }
}

public static class VoicePhrasePolicy
{
    private static readonly Regex TemplateVariable = new(@"\{\{([A-Za-z][A-Za-z0-9_]{0,39})\}\}", RegexOptions.Compiled);

    public static bool Matches(string? configuredPhrase, string? recognizedPhrase)
    {
        var configured = Normalize(configuredPhrase);
        var recognized = Normalize(recognizedPhrase);
        return configured.Length > 0 && string.Equals(configured, recognized, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryMatchTemplate(string? configuredPhrase, string? recognizedPhrase,
        out IReadOnlyDictionary<string, string> variables)
    {
        variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(configuredPhrase) || string.IsNullOrWhiteSpace(recognizedPhrase)) return false;
        var placeholders = TemplateVariable.Matches(configuredPhrase);
        if (placeholders.Count == 0) return false;

        var pattern = new StringBuilder("^");
        var names = new List<string>();
        var position = 0;
        foreach (Match placeholder in placeholders)
        {
            var literal = Normalize(configuredPhrase[position..placeholder.Index]);
            if (literal.Length > 0)
            {
                if (pattern.Length > 1) pattern.Append(@"\s+");
                pattern.Append(Regex.Escape(literal).Replace(@"\ ", @"\s+"));
            }
            if (pattern.Length > 1) pattern.Append(@"\s+");
            var groupName = $"value{names.Count}";
            names.Add(placeholder.Groups[1].Value);
            pattern.Append($"(?<{groupName}>[\\p{{L}}\\p{{N}}]+(?:\\s+[\\p{{L}}\\p{{N}}]+)*)");
            position = placeholder.Index + placeholder.Length;
        }

        var finalLiteral = Normalize(configuredPhrase[position..]);
        if (finalLiteral.Length > 0)
        {
            pattern.Append(@"\s+");
            pattern.Append(Regex.Escape(finalLiteral).Replace(@"\ ", @"\s+"));
        }
        pattern.Append('$');

        Match match;
        try { match = Regex.Match(NormalizePreservingCase(recognizedPhrase), pattern.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)); }
        catch (RegexMatchTimeoutException) { return false; }
        if (!match.Success) return false;

        var captured = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < names.Count; index++)
            captured[names[index]] = match.Groups[$"value{index}"].Value.Trim();
        variables = captured;
        return true;
    }

    public static bool HasTemplateVariables(string? phrase)
        => !string.IsNullOrWhiteSpace(phrase) && TemplateVariable.IsMatch(phrase);

    private static string NormalizePreservingCase(string phrase)
    {
        var decomposed = phrase.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            if (char.IsLetterOrDigit(character)) result.Append(character);
            else if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }
        return result.ToString().Trim();
    }

    public static string Normalize(string? phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return string.Empty;
        var decomposed = phrase.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                continue;
            if (char.IsLetterOrDigit(character)) result.Append(char.ToLowerInvariant(character));
            else if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }
        return result.ToString().Trim();
    }

    private static string NormalizeForConflict(string? phrase)
        => Normalize(string.IsNullOrWhiteSpace(phrase) ? phrase : TemplateVariable.Replace(phrase, " variavel "));

    public static bool HasDuplicate(IEnumerable<string> phrases)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var phrase in phrases)
        {
            var normalized = NormalizeForConflict(phrase);
            if (normalized.Length > 0 && !seen.Add(normalized)) return true;
        }
        return false;
    }

    public static bool ConflictsWith(IEnumerable<string> phrases, IEnumerable<string> existingPhrases)
    {
        var existing = existingPhrases.Select(NormalizeForConflict).Where(value => value.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        return phrases.Select(NormalizeForConflict).Any(value => value.Length > 0 && existing.Contains(value));
    }

    public static bool StartsWith(string? configuredPhrase, string? recognizedPhrase)
    {
        var configured = Normalize(configuredPhrase);
        var recognized = Normalize(recognizedPhrase);
        return configured.Length > 0 && recognized.Length > configured.Length &&
            recognized.StartsWith(configured, StringComparison.OrdinalIgnoreCase) &&
            recognized[configured.Length] == ' ';
    }

    public static string RemovePrefix(string? configuredPhrase, string? recognizedPhrase)
    {
        if (!StartsWith(configuredPhrase, recognizedPhrase)) return string.Empty;
        var configured = Normalize(configuredPhrase);
        var recognized = Normalize(recognizedPhrase);
        return recognized[(configured.Length + 1)..].Trim();
    }
}

public static class VoiceDictationPolicy
{
    public static readonly TimeSpan SilenceTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan MaximumSegmentDuration = TimeSpan.FromSeconds(25);
    public const int PcmBytesPerSecond = 32_000;

    public static bool HasSilenceTimedOut(DateTimeOffset lastSpeechAt, DateTimeOffset now)
        => now - lastSpeechAt >= SilenceTimeout;

    public static bool HasReachedMaximumSegment(int pcmByteLength)
        => pcmByteLength >= MaximumSegmentDuration.TotalSeconds * PcmBytesPerSecond;

    public static bool IsEditableNativeControlClass(string? className)
        => className is not null && (className.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            className.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) ||
            className.StartsWith("WindowsForms10.EDIT", StringComparison.OrdinalIgnoreCase) ||
            className.StartsWith("Scintilla", StringComparison.OrdinalIgnoreCase));
}

public static class VoiceModelIdlePolicy
{
    public static readonly TimeSpan UnloadTimeout = TimeSpan.FromMinutes(15);

    public static bool ShouldUnload(DateTimeOffset lastUsedAt, DateTimeOffset now)
        => now - lastUsedAt >= UnloadTimeout;
}

public static class VoiceWakeWordPolicy
{
    public const int AmbiguousLetterConfidenceFloorPercent = 80;
    public const int PcmBytesPerSecond = VoiceDictationPolicy.PcmBytesPerSecond;
    public static readonly TimeSpan MaximumUnfinishedUtteranceDuration = TimeSpan.FromSeconds(30);

    public static bool ShouldResetUnfinishedUtterance(int pcmByteLength)
        => pcmByteLength >= MaximumUnfinishedUtteranceDuration.TotalSeconds * PcmBytesPerSecond;

    public static string[] ParseAdditionalWakeWords(string? value)
        => (value ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(VoicePhrasePolicy.Normalize)
            .Where(word => word.Length > 0 && !word.Contains(' '))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static bool IsWakeWordToken(string? token, IEnumerable<string>? additionalWords = null)
    {
        var normalized = VoicePhrasePolicy.Normalize(token);
        return normalized is "jay" or "jey" or "jei" or "j" ||
            additionalWords?.Any(word => string.Equals(normalized, VoicePhrasePolicy.Normalize(word), StringComparison.OrdinalIgnoreCase)) == true;
    }

    public static int GetMinimumConfidencePercent(string? token, int configuredMinimum)
    {
        var minimum = Math.Clamp(configuredMinimum, 0, 100);
        return VoicePhrasePolicy.Normalize(token) == "j"
            ? Math.Max(minimum, AmbiguousLetterConfidenceFloorPercent)
            : minimum;
    }
}

public static class ReleaseVersionComparison
{
    public static bool IsUpdateAvailable(string installedVersion, string releaseTag)
    {
        var normalizedTag = releaseTag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(installedVersion.Split('+')[0], out var installed) ||
            !Version.TryParse(normalizedTag, out var latest))
            throw new FormatException("A versão instalada ou a versão da release é inválida.");

        return latest > installed;
    }
}
