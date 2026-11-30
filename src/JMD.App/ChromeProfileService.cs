using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace JMD.App;

internal sealed record ChromeProfileOption(string DisplayName, string DirectoryName);

internal static class ChromeProfileService
{
    private static string UserDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "User Data");

    public static bool IsProfileAvailable(string directoryName)
        => !string.IsNullOrWhiteSpace(directoryName) && Directory.Exists(Path.Combine(UserDataDirectory, directoryName));

    public static IReadOnlyList<ChromeProfileOption> GetProfiles()
    {
        var profiles = new List<ChromeProfileOption> { new("Perfil padrão do Chrome", string.Empty) };
        try
        {
            var localState = Path.Combine(UserDataDirectory, "Local State");
            if (!File.Exists(localState)) return profiles;
            using var document = JsonDocument.Parse(File.ReadAllText(localState));
            if (!document.RootElement.TryGetProperty("profile", out var profileRoot) ||
                !profileRoot.TryGetProperty("info_cache", out var infoCache) || infoCache.ValueKind != JsonValueKind.Object)
                return profiles;

            foreach (var profile in infoCache.EnumerateObject().OrderBy(entry => entry.Name == "Default" ? 0 : 1).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(Path.Combine(UserDataDirectory, profile.Name))) continue;
                var displayName = profile.Value.TryGetProperty("name", out var name) ? name.GetString() : null;
                if (string.IsNullOrWhiteSpace(displayName)) displayName = profile.Name == "Default" ? "Pessoal" : profile.Name;
                profiles.Add(new ChromeProfileOption(displayName, profile.Name));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // Keep the default browser option available if Chrome's profile metadata cannot be read.
        }
        return profiles;
    }

    public static string? FindChromeExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
        };
        var executable = candidates.FirstOrDefault(File.Exists);
        if (executable is not null) return executable;
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var appPath = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe");
                var registeredPath = appPath?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(registeredPath) && File.Exists(registeredPath)) return registeredPath;
            }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }
}
