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
        if (!IsInstalled(SupportedBrowser.Chrome) && !IsInstalled(SupportedBrowser.Edge))
            try { File.Delete(HostManifestPath); } catch (IOException) { }
    }

    public static void OpenExtensionPage(SupportedBrowser browser)
    {
        var url = browser == SupportedBrowser.Chrome ? "chrome://extensions" : "edge://extensions";
        var executable = browser == SupportedBrowser.Chrome
            ? Environment.GetEnvironmentVariable("ProgramFiles") is { } pf ? Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe") : "chrome.exe"
            : Environment.GetEnvironmentVariable("ProgramFiles(x86)") is { } pf86 ? Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe") : "msedge.exe";
        Process.Start(new ProcessStartInfo(executable, url) { UseShellExecute = true });
    }

    private static string HostManifestPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", "browser-native-host.json");
    private static string RegistryPath(SupportedBrowser browser) => $"Software\\{(browser == SupportedBrowser.Chrome ? "Google\\Chrome" : "Microsoft\\Edge")}\\NativeMessagingHosts\\{HostName}";
}
