using Panel = System.Windows.Controls.Panel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JMD.Core;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using Orientation = System.Windows.Controls.Orientation;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;

namespace JMD.App;

internal sealed class ApplicationToolboxSettingsWindow : Window
{
    public ApplicationToolboxProfile Draft { get; }
    public bool CreateWorkflowRequested { get; private set; }
    public bool RestrictNewWorkflow => _restrict.IsChecked == true;
    private readonly CheckBox _restrict = new() { Content = "Novo workflow exclusivo deste aplicativo", IsChecked = true, Foreground = Brushes.White };
    private readonly ListBox _selected = new() { MinHeight = 180, MaxHeight = 260 };
    private readonly ListBox _available = new() { MinHeight = 150, MaxHeight = 230 };
    private readonly TextBlock _notice = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    public ApplicationToolboxSettingsWindow(ApplicationToolboxProfile profile, IReadOnlyList<ToolboxCommandOption> commands)
    {
        Draft = profile.Clone();
        Title = "Toolbox · " + profile.ApplicationName;
        Width = 700; Height = 760; MinWidth = 540; MinHeight = 480;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(25, 29, 36)); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(20) }; Content = root;
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        footer.Children.Add(_notice);
        var actions = new WrapPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        Add(actions, "Cancelar", () => DialogResult = false);
        Add(actions, "Salvar toolbox", () => DialogResult = true);
        footer.Children.Add(actions);
        var body = new StackPanel(); root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Text(body, "Toolbox de " + profile.ApplicationName, 20);
        Text(body, "Escolha os comandos que quer ter à mão. Arraste as bordas do toolbox para posicioná-lo sobre a janela.", 12);
        var orientation = new CheckBox { Content = "Organizar na vertical", IsChecked = Draft.Vertical, Foreground = Brushes.White, Margin = new Thickness(0, 12, 0, 6) };
        orientation.Checked += (_, _) => Draft.Vertical = true; orientation.Unchecked += (_, _) => Draft.Vertical = false; body.Children.Add(orientation);
        var labels = new CheckBox { Content = "Mostrar nomes junto aos ícones", IsChecked = Draft.ShowLabels, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 10) };
        labels.Checked += (_, _) => Draft.ShowLabels = true; labels.Unchecked += (_, _) => Draft.ShowLabels = false; body.Children.Add(labels);
        Text(body, "Botões do toolbox", 14); body.Children.Add(_selected);
        var edit = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        Add(edit, "↑ Subir", () => Move(-1)); Add(edit, "↓ Descer", () => Move(1));
        Add(edit, "Remover", () => { if (_selected.SelectedItem is ListBoxItem { Tag: ApplicationToolboxButton item }) { Draft.Buttons.Remove(item); RenderSelected(); } });
        Add(edit, "Redefinir posição", () => { Draft.AnchorX = 1; Draft.AnchorY = .25; _notice.Text = "A posição será restaurada ao salvar."; }); body.Children.Add(edit);
        Text(body, "Nome curto do botão selecionado (opcional)", 11);
        var shortName = new TextBox { Margin = new Thickness(0, 4, 0, 12), Padding = new Thickness(8), MaxLength = 80 };
        body.Children.Add(shortName);
        _selected.SelectionChanged += (_, _) => shortName.Text = (_selected.SelectedItem as ListBoxItem)?.Tag is ApplicationToolboxButton item ? item.Label : "";
        shortName.TextChanged += (_, _) => { if (_selected.SelectedItem is ListBoxItem { Tag: ApplicationToolboxButton item }) item.Label = shortName.Text; };
        Text(body, "Adicionar comando JMD ou workflow", 14);
        var search = new TextBox { Margin = new Thickness(0, 6, 0, 8), Padding = new Thickness(8), ToolTip = "Pesquisar por nome ou descrição" };
        System.Windows.Automation.AutomationProperties.SetName(search, "Pesquisar comandos para o toolbox"); body.Children.Add(search); body.Children.Add(_available);
        var addActions = new WrapPanel { Margin = new Thickness(0, 6, 0, 16) };
        Add(addActions, "Adicionar comando selecionado", () =>
        {
            if (_available.SelectedItem is not ListBoxItem { Tag: ToolboxCommandOption command }) return;
            if (Draft.Buttons.Count >= ApplicationToolboxPolicy.MaximumButtons) { _notice.Text = $"Use até {ApplicationToolboxPolicy.MaximumButtons} botões por toolbox."; return; }
            if (Draft.Buttons.Any(button => button.CommandId == command.Id)) { _notice.Text = "Este comando já está no toolbox."; return; }
            Draft.Buttons.Add(new() { CommandId = command.Id }); RenderSelected();
        }); body.Children.Add(addActions);
        Text(body, "Criar uma nova automação", 14); body.Children.Add(_restrict);
        Add(body, "Criar workflow no Studio…", () => { CreateWorkflowRequested = true; DialogResult = true; });
        Text(body, "O workflow salvo será adicionado automaticamente a este toolbox. Ícones de workflows podem ser alterados no Studio.", 11);
        search.TextChanged += (_, _) => RenderAvailable();
        RenderSelected(); RenderAvailable();

        void RenderAvailable()
        {
            _available.Items.Clear();
            foreach (var command in commands.Where(command => $"{command.Name} {command.Description}".Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
                _available.Items.Add(Row(command, command.Name + (command.Enabled ? "" : " · desativado")));
        }
        void RenderSelected()
        {
            _selected.Items.Clear();
            foreach (var button in Draft.Buttons)
            {
                var command = commands.FirstOrDefault(command => command.Id == button.CommandId);
                var row = Row(command, button.Label.Length > 0 ? button.Label : command?.Name ?? "Comando removido: " + button.CommandId);
                row.Tag = button; _selected.Items.Add(row);
            }
        }
        void Move(int offset)
        {
            var index = _selected.SelectedIndex; var next = index + offset;
            if (index < 0 || next < 0 || next >= Draft.Buttons.Count) return;
            var item = Draft.Buttons[index]; Draft.Buttons.RemoveAt(index); Draft.Buttons.Insert(next, item);
            RenderSelected(); _selected.SelectedIndex = next;
        }
    }

    private static ListBoxItem Row(ToolboxCommandOption? command, string name)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Image { Source = CommandIconService.Image(command?.Id ?? "workflow", command?.IconDataUrl), Width = 28, Height = 28, Margin = new Thickness(0, 0, 8, 0) });
        content.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return new ListBoxItem { Content = content, Tag = command, ToolTip = command?.Description, Padding = new Thickness(6), Opacity = command?.Enabled == false ? .55 : 1 };
    }
    private static void Text(Panel panel, string text, int size) => panel.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6) });
    private static void Add(Panel panel, string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 3, 6, 3) };
        button.Click += (_, _) => action(); panel.Children.Add(button);
    }
}
