using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Clipboard = System.Windows.Clipboard;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace JMD.App;

internal sealed class BrowserPluginSetupWindow : Window
{
    private readonly SupportedBrowser _browser;
    private readonly TextBlock _hostStatus = new();
    private readonly TextBlock _extensionStatus = new();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public BrowserPluginSetupWindow(SupportedBrowser browser)
    {
        _browser = browser;
        var name = BrowserName(browser);
        Title = "Configurar plugin de navegador";
        Width = 560; Height = 620; MinWidth = 500; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));

        var root = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(20),
            Child = new DockPanel()
        };
        Content = root;
        var panel = (DockPanel)root.Child;

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var close = MakeButton("Fechar", primary: true);
        close.IsDefault = true;
        close.Click += (_, _) => Close();
        footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);

        var heading = new TextBlock
        {
            Text = $"Configurar plugin no {name}", Foreground = Brushes.White,
            FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6)
        };
        WindowDragBehavior.Attach(this, heading);
        var header = new StackPanel();
        header.Children.Add(heading);
        header.Children.Add(new TextBlock
        {
            Text = "O JMD oferece suporte a Google Chrome e Microsoft Edge. Firefox e Brave não fazem parte desta integração.",
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 11,
            TextWrapping = TextWrapping.Wrap
        });
        DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);

        var content = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        content.Children.Add(StepCard(1, "Canal local do JMD", "Já configurei a comunicação do JMD com este navegador.", _hostStatus));
        var openPage = MakeButton($"Abrir página de extensões do {name}", primary: false);
        openPage.HorizontalAlignment = HorizontalAlignment.Left;
        openPage.Margin = new Thickness(38, 0, 0, 10);
        openPage.Click += (_, _) =>
        {
            try { BrowserPluginSetup.OpenExtensionPage(_browser); }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            { _extensionStatus.Text = $"Não consegui abrir o navegador: {exception.Message}"; }
        };
        content.Children.Add(openPage);

        content.Children.Add(StepCard(2, "Ative o modo do desenvolvedor",
            $"Na página {(browser == SupportedBrowser.Chrome ? "chrome://extensions" : "edge://extensions")}, ligue a chave “Modo do desenvolvedor”. Os botões de desenvolvimento aparecerão no topo da página."));
        content.Children.Add(StepCard(3, "Carregue a pasta do plugin",
            "Depois de ativar o modo do desenvolvedor, clique em “Carregar sem compactação” no topo da página. Na janela de seleção, escolha a pasta abaixo, que contém o arquivo manifest.json. Não selecione um arquivo .zip."));

        var pathRow = new DockPanel { Margin = new Thickness(38, -3, 0, 10) };
        var copyPath = MakeButton("Copiar caminho", primary: false);
        DockPanel.SetDock(copyPath, Dock.Right); pathRow.Children.Add(copyPath);
        var path = new TextBox
        {
            Text = BrowserPluginSetup.ExtensionDirectory, IsReadOnly = true,
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(36, 39, 48)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)), Padding = new Thickness(8, 6, 8, 6),
            VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Selecione esta pasta no botão Carregar sem compactação"
        };
        pathRow.Children.Add(path);
        copyPath.Click += (_, _) =>
        {
            try { Clipboard.SetText(path.Text); copyPath.Content = "Copiado"; }
            catch (InvalidOperationException) { copyPath.Content = "Tente novamente"; }
        };
        content.Children.Add(pathRow);
        var openFolder = MakeButton("Abrir pasta no Explorador", primary: false);
        openFolder.HorizontalAlignment = HorizontalAlignment.Left;
        openFolder.Margin = new Thickness(38, 0, 0, 10);
        openFolder.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{BrowserPluginSetup.ExtensionDirectory}\"") { UseShellExecute = true }); }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            { _extensionStatus.Text = $"Não consegui abrir a pasta: {exception.Message}"; }
        };
        content.Children.Add(openFolder);

        content.Children.Add(StepCard(4, "Confirmação automática", "Depois que carregar a pasta, a extensão se conecta ao JMD. Se ela já estava instalada antes de atualizar o JMD, clique em “Recarregar” no cartão da extensão ou reinicie o navegador.", _extensionStatus));
        content.Children.Add(new TextBlock
        {
            Text = "Chrome e Edge usam o mesmo formato de extensão Chromium, mas cada navegador precisa ser configurado separadamente.",
            Foreground = new SolidColorBrush(Color.FromRgb(135, 140, 151)), FontSize = 10,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(38, 1, 0, 0)
        });
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content });

        _statusTimer.Tick += (_, _) => RefreshStatus();
        Loaded += (_, _) => { RefreshStatus(); _statusTimer.Start(); };
        Closed += (_, _) => _statusTimer.Stop();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } };
    }

    private void RefreshStatus()
    {
        var registered = BrowserPluginSetup.IsInstalled(_browser);
        _hostStatus.Text = registered ? "Concluído · registro do host local encontrado." : "Pendente · o host local não está registrado.";
        _hostStatus.Foreground = new SolidColorBrush(registered ? Color.FromRgb(180, 243, 106) : Color.FromRgb(255, 190, 120));
        var connected = registered && BrowserPluginSetup.IsConnectedRecently(_browser);
        _extensionStatus.Text = connected
            ? "Concluído · a extensão conectou ao JMD recentemente."
            : "Aguardando · carregue a pasta indicada no navegador; vou atualizar este estado quando a extensão conectar.";
        _extensionStatus.Foreground = new SolidColorBrush(connected ? Color.FromRgb(180, 243, 106) : Color.FromRgb(150, 155, 167));
    }

    private static Border StepCard(int number, string title, string details, TextBlock? status = null)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold });
        body.Children.Add(new TextBlock { Text = details, Foreground = new SolidColorBrush(Color.FromRgb(174, 179, 190)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        if (status is not null)
        {
            status.FontSize = 10; status.TextWrapping = TextWrapping.Wrap; status.Margin = new Thickness(0, 5, 0, 0);
            body.Children.Add(status);
        }
        var badge = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
            Child = new TextBlock { Text = number.ToString(), Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var row = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left); row.Children.Add(badge);
        var inner = new Border { Child = body, Margin = new Thickness(10, 0, 0, 0) };
        row.Children.Add(inner);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), BorderBrush = new SolidColorBrush(Color.FromRgb(49, 52, 61)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 8), Child = row
        };
    }

    private static System.Windows.Controls.Button MakeButton(string text, bool primary) => new()
    {
        Content = text, Padding = new Thickness(12, 7, 12, 7),
        Background = primary ? new SolidColorBrush(Color.FromRgb(180, 243, 106)) : new SolidColorBrush(Color.FromRgb(49, 53, 63)),
        Foreground = primary ? new SolidColorBrush(Color.FromRgb(23, 25, 31)) : Brushes.White,
        BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand
    };

    private static string BrowserName(SupportedBrowser browser)
        => browser == SupportedBrowser.Chrome ? "Google Chrome" : "Microsoft Edge";
}
