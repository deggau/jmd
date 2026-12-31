using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Image = System.Windows.Controls.Image;
using Brushes = System.Windows.Media.Brushes;

namespace JMD.App;

internal sealed partial class CustomShortcutEditorWindow
{
    private string? _workflowIconDataUrl;
    private string _applicationScopeKey = "";
    private string _applicationScopeName = "";
    private bool _restrictToApplication;
    public string? WorkflowIconDataUrl => _workflowIconDataUrl;
    public string WorkflowApplicationKey => _restrictToApplication ? _applicationScopeKey : "";
    public string WorkflowApplicationName => _restrictToApplication ? _applicationScopeName : "";

    private UIElement BuildWorkflowAppearance()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 8) };
        panel.Children.Add(StudioText("Ícone do workflow", 12, true));
        var icon = new Image { Source = CommandIconService.Image("workflow", _workflowIconDataUrl), Width = 52, Height = 52,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8) };
        panel.Children.Add(icon);
        var buttons = new WrapPanel();
        AddStudioButton(buttons, "Escolher imagem…", () =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Ícone do workflow", Filter = "Imagens|*.png;*.jpg;*.jpeg;*.bmp;*.ico" };
            if (picker.ShowDialog(this) != true) return;
            try { _workflowIconDataUrl = CommandIconService.Import(picker.FileName); icon.Source = CommandIconService.Image("workflow", _workflowIconDataUrl); }
            catch (Exception exception) { StudioStatus("Não foi possível carregar a imagem: " + exception.Message, true); }
        });
        AddStudioButton(buttons, "Restaurar padrão", () => { _workflowIconDataUrl = null; icon.Source = CommandIconService.Image("workflow"); });
        panel.Children.Add(buttons);
        if (_applicationScopeKey.Length > 0)
        {
            var restrict = new CheckBox { Content = "Usar somente em " + _applicationScopeName, IsChecked = _restrictToApplication,
                Foreground = Brushes.White, Margin = new Thickness(0, 12, 0, 0) };
            restrict.Checked += (_, _) => _restrictToApplication = true; restrict.Unchecked += (_, _) => _restrictToApplication = false;
            panel.Children.Add(restrict);
            panel.Children.Add(StudioText("Desmarque para permitir o uso deste workflow em outros aplicativos.", 11));
        }
        return panel;
    }
}
