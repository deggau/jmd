using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace JMD.App;

internal enum SupportedBrowser { Chrome, Edge }

internal static class BrowserPluginSetup
{
    private const string HostName = "com.jmd.browser_audio";
    private const string ExtensionId = "jopfffoodicbdojiebodidjpdbjlkojd";

    public static string ExtensionDirectory => Path.Combine(AppContext.BaseDirectory, "BrowserPlugin");

    public static bool IsInstalled(SupportedBrowser browser)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryPath(browser));
        return key is not null && string.Equals(key.GetValue(null) as string, HostManifestPath, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsConnectedRecently(SupportedBrowser browser)
    {
        try
        {
            var timestamp = File.ReadAllText(ConnectionStatusPath(browser));
            return DateTimeOffset.TryParse(timestamp, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var connectedAt) &&
                DateTimeOffset.UtcNow - connectedAt.ToUniversalTime() < TimeSpan.FromMinutes(3);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static void RecordConnection(string browserName)
    {
        var browser = string.Equals(browserName, "Edge", StringComparison.OrdinalIgnoreCase)
            ? SupportedBrowser.Edge : SupportedBrowser.Chrome;
        Directory.CreateDirectory(Path.GetDirectoryName(ConnectionStatusPath(browser))!);
        File.WriteAllText(ConnectionStatusPath(browser), DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void Install(SupportedBrowser browser)
    {
        if (!Directory.Exists(ExtensionDirectory))
            throw new DirectoryNotFoundException("Os arquivos do plugin do navegador não estão na pasta instalada do JMD.");
        var hostManifest = new
        {
            name = HostName,
            description = "Integração local do JMD com áudio das abas do navegador",
            path = Path.Combine(AppContext.BaseDirectory, "JMD.App.exe"),
            args = new[] { "--native-messaging" },
            type = "stdio",
            allowed_origins = new[] { $"chrome-extension://{ExtensionId}/" }
        };
        Directory.CreateDirectory(Path.GetDirectoryName(HostManifestPath)!);
        File.WriteAllText(HostManifestPath, JsonSerializer.Serialize(hostManifest, new JsonSerializerOptions { WriteIndented = true }));
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath(browser));
        key.SetValue(null, HostManifestPath, RegistryValueKind.String);
    }

    public static void Uninstall(SupportedBrowser browser)
    {
        Registry.CurrentUser.DeleteSubKeyTree(RegistryPath(browser), throwOnMissingSubKey: false);
        try { File.Delete(ConnectionStatusPath(browser)); } catch (IOException) { }
        if (!IsInstalled(SupportedBrowser.Chrome) && !IsInstalled(SupportedBrowser.Edge))
            try { File.Delete(HostManifestPath); } catch (IOException) { }
    }

    public static void OpenExtensionPage(SupportedBrowser browser)
    {
        var url = browser == SupportedBrowser.Chrome ? "chrome://extensions" : "edge://extensions";
        var executableName = browser == SupportedBrowser.Chrome ? "chrome.exe" : "msedge.exe";
        var vendor = browser == SupportedBrowser.Chrome ? "Google" : "Microsoft";
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), vendor, browser == SupportedBrowser.Chrome ? "Chrome" : "Edge", "Application", executableName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), vendor, browser == SupportedBrowser.Chrome ? "Chrome" : "Edge", "Application", executableName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), vendor, browser == SupportedBrowser.Chrome ? "Chrome" : "Edge", "Application", executableName)
        };
        var executable = candidates.FirstOrDefault(File.Exists) ?? executableName;
        Process.Start(new ProcessStartInfo(executable, url) { UseShellExecute = true });
    }

    private static string HostManifestPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", "browser-native-host.json");
    private static string ConnectionStatusPath(SupportedBrowser browser) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", $"browser-plugin-{browser.ToString().ToLowerInvariant()}-connected.txt");
    private static string RegistryPath(SupportedBrowser browser) => $"Software\\{(browser == SupportedBrowser.Chrome ? "Google\\Chrome" : "Microsoft\\Edge")}\\NativeMessagingHosts\\{HostName}";
}
