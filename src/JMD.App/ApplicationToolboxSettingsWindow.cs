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
    private bool _colorValid = true;
    private readonly CheckBox _restrict = new() { Content = "Novo workflow exclusivo deste aplicativo", IsChecked = true, Foreground = Brushes.White };
    private readonly ListBox _selected = new() { MinHeight = 160 };
    private readonly ListBox _available = new() { MinHeight = 160 };
    private readonly TextBlock _notice = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    public ApplicationToolboxSettingsWindow(ApplicationToolboxProfile profile, IReadOnlyList<ToolboxCommandOption> commands)
    {
        Draft = profile.Clone(); ApplicationToolboxPolicy.NormalizeProfile(Draft);
        ApplicationToolboxTheme.Configure(this);
        Title = "Toolbox · " + profile.ApplicationName;
        Width = 960; Height = 820; MinWidth = 720; MinHeight = 540;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(25, 29, 36)); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(20) }; Content = root;
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        footer.Children.Add(_notice);
        var actions = new WrapPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        Add(actions, "Cancelar", () => DialogResult = false);
        Add(actions, "Salvar toolbox", () => { if (ValidateColor()) DialogResult = true; });
        footer.Children.Add(actions);
        var body = new StackPanel();
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        var commandsArea = new Grid { Height = 295, Margin = new Thickness(0, 8, 0, 8) };
        commandsArea.ColumnDefinitions.Add(new ColumnDefinition());
        commandsArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
        commandsArea.ColumnDefinitions.Add(new ColumnDefinition());
        var availableArea = new DockPanel(); var selectedArea = new DockPanel();
        Grid.SetColumn(selectedArea, 2); commandsArea.Children.Add(availableArea); commandsArea.Children.Add(selectedArea);
        var availableTitle = new TextBlock { Text = "1. Escolha um comando", FontSize = 14, Margin = new Thickness(0, 6, 0, 8) };
        DockPanel.SetDock(availableTitle, Dock.Top); availableArea.Children.Add(availableTitle);
        var selectedTitle = new TextBlock { Text = "2. Botões no toolbox (0)", FontSize = 14, Margin = new Thickness(0, 6, 0, 8) };
        DockPanel.SetDock(selectedTitle, Dock.Top); selectedArea.Children.Add(selectedTitle);
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(8), ToolTip = "Pesquisar comandos por nome ou descrição" };
        System.Windows.Automation.AutomationProperties.SetName(search, "Pesquisar comandos para o toolbox");
        DockPanel.SetDock(search, Dock.Top); availableArea.Children.Add(search); availableArea.Children.Add(_available);
        selectedArea.Children.Add(_selected);
        var previewButtons = new WrapPanel { Margin = new Thickness(5) };
        var previewSurface = new System.Windows.Controls.Border { Child = previewButtons, CornerRadius = new CornerRadius(10), Padding = new Thickness(6), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        var transfers = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
        Grid.SetColumn(transfers, 1); commandsArea.Children.Add(transfers);
        var addButton = Add(transfers, "Adicionar ao toolbox →", AddSelected);
        addButton.IsEnabled = false;
        _available.SelectionChanged += (_, _) => addButton.IsEnabled = _available.SelectedItem is ListBoxItem { Tag: ToolboxCommandOption };
        _available.MouseDoubleClick += (_, _) => AddSelected();
        Add(transfers, "← Remover botão", () =>
        {
            if (_selected.SelectedItem is ListBoxItem { Tag: ApplicationToolboxButton item })
            { Draft.Buttons.Remove(item); RenderSelected(); RenderAvailable(); _notice.Text = "Botão removido. Clique em Salvar toolbox para aplicar."; }
        });
        Text(body, "Toolbox de " + profile.ApplicationName, 20);
        Text(body, "Selecione um comando à esquerda e clique em Adicionar ao toolbox. Os botões escolhidos aparecem à direita. Clique em Salvar toolbox para aplicar.", 12);
        body.Children.Add(commandsArea);
        var edit = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        Add(edit, "↑ Subir", () => Move(-1)); Add(edit, "↓ Descer", () => Move(1));
        Add(edit, "Redefinir posição", () => { Draft.AnchorX = 1; Draft.AnchorY = .25; _notice.Text = "A posição será restaurada ao salvar."; }); body.Children.Add(edit);
        Text(body, "Nome curto do botão selecionado (opcional)", 11);
        var shortName = new TextBox { Margin = new Thickness(0, 4, 0, 12), Padding = new Thickness(8), MaxLength = 80 };
        body.Children.Add(shortName);
        _selected.SelectionChanged += (_, _) => shortName.Text = (_selected.SelectedItem as ListBoxItem)?.Tag is ApplicationToolboxButton item ? item.Label : "";
        shortName.TextChanged += (_, _) =>
        {
            if (_selected.SelectedItem is not ListBoxItem { Tag: ApplicationToolboxButton item, Content: Grid row }) return;
            item.Label = shortName.Text;
            ((TextBlock)row.Children[1]).Text = item.Label.Length > 0 ? item.Label : commands.FirstOrDefault(command => command.Id == item.CommandId)?.Name ?? "Comando removido: " + item.CommandId;
        };
        Text(body, "Tamanho e aparência", 16);
        var preview = new Viewbox { Child = previewSurface, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            MaxHeight = 160, MaxWidth = 800, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 10) };
        Text(body, "Prévia do toolbox", 12); body.Children.Add(preview);
        var orientation = new CheckBox { Content = "Organizar na vertical", IsChecked = Draft.Vertical, Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 6) };
        orientation.Checked += (_, _) => { Draft.Vertical = true; RenderPreview(); };
        orientation.Unchecked += (_, _) => { Draft.Vertical = false; RenderPreview(); }; body.Children.Add(orientation);
        var labels = new CheckBox { Content = "Mostrar nomes junto aos ícones", IsChecked = Draft.ShowLabels, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 10) };
        labels.Checked += (_, _) => { Draft.ShowLabels = true; RenderPreview(); };
        labels.Unchecked += (_, _) => { Draft.ShowLabels = false; RenderPreview(); }; body.Children.Add(labels);
        Slider(body, "Tamanho do toolbox e dos botões", .6, 2, .1, Draft.ButtonScale, value => { Draft.ButtonScale = value; RenderPreview(); }, value => $"{value:P0}");
        Slider(body, "Largura máxima (reorganiza os botões)", 100, 1200, 20, Draft.MaximumWidth, value => { Draft.MaximumWidth = value; RenderPreview(); }, value => $"{value:0} px");
        Slider(body, "Altura máxima (reorganiza os botões)", 100, 1000, 20, Draft.MaximumHeight, value => { Draft.MaximumHeight = value; RenderPreview(); }, value => $"{value:0} px");
        Text(body, "Cor do toolbox", 13);
        var colors = new WrapPanel(); body.Children.Add(colors);
        var colorValue = new TextBox { Text = Draft.BackgroundColor, Width = 100, MaxLength = 7, Padding = new Thickness(8), Margin = new Thickness(0, 3, 6, 3), ToolTip = "Cor hexadecimal: #RRGGBB" };
        colors.Children.Add(colorValue);
        foreach (var (name, color) in new[] { ("Escuro", "#1D2129"), ("Claro", "#F1F5F9"), ("Azul", "#173D65"), ("Verde", "#164E3B"), ("Roxo", "#4C2766") })
        {
            var swatch = Add(colors, name, () => colorValue.Text = color);
            swatch.Background = ApplicationToolboxTheme.Background(color); swatch.Foreground = ApplicationToolboxTheme.Foreground(color);
        }
        Add(colors, "Outra cor…", () =>
        {
            using var picker = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(Draft.BackgroundColor) };
            if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                colorValue.Text = $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
        });
        colorValue.TextChanged += (_, _) =>
        {
            var valid = _colorValid = colorValue.Text.Length == 7 && colorValue.Text[0] == '#' && colorValue.Text.Skip(1).All(char.IsAsciiHexDigit);
            colorValue.BorderBrush = valid ? Brushes.SlateGray : Brushes.OrangeRed;
            if (valid) { Draft.BackgroundColor = ApplicationToolboxPolicy.NormalizeColor(colorValue.Text); RenderPreview(); }
        };
        Text(body, "Arraste as bordas para mover. Arraste o canto inferior direito do overlay para redimensionar o toolbox e seus botões juntos.", 11);
        Text(body, "Criar uma nova automação", 14); body.Children.Add(_restrict);
        Add(body, "Criar workflow no Studio…", () => { if (ValidateColor()) { CreateWorkflowRequested = true; DialogResult = true; } });
        Text(body, "O workflow salvo será adicionado automaticamente a este toolbox. Ícones de workflows podem ser alterados no Studio.", 11);
        search.TextChanged += (_, _) => RenderAvailable();
        shortName.TextChanged += (_, _) => RenderPreview();
        RenderSelected(); RenderAvailable(); RenderPreview();

        void RenderAvailable()
        {
            _available.Items.Clear();
            foreach (var command in commands.Where(command => $"{command.Name} {command.Description}".Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
                _available.Items.Add(Row(command, command.Name + (Draft.Buttons.Any(button => button.CommandId == command.Id) ? " · adicionado" : command.Enabled ? "" : " · desativado")));
        }
        void RenderSelected()
        {
            _selected.Items.Clear();
            selectedTitle.Text = $"2. Botões no toolbox ({Draft.Buttons.Count})";
            foreach (var button in Draft.Buttons)
            {
                var command = commands.FirstOrDefault(command => command.Id == button.CommandId);
                var row = Row(command, button.Label.Length > 0 ? button.Label : command?.Name ?? "Comando removido: " + button.CommandId);
                row.Tag = button; _selected.Items.Add(row);
            }
            RenderPreview();
        }
        void AddSelected()
        {
            if (_available.SelectedItem is not ListBoxItem { Tag: ToolboxCommandOption command }) { _notice.Text = "Selecione um comando na lista da esquerda."; return; }
            if (Draft.Buttons.Any(button => button.CommandId == command.Id)) { _notice.Text = "Este comando já está no toolbox."; return; }
            if (Draft.Buttons.Count >= ApplicationToolboxPolicy.MaximumButtons) { _notice.Text = $"Use até {ApplicationToolboxPolicy.MaximumButtons} botões por toolbox."; return; }
            Draft.Buttons.Add(new() { CommandId = command.Id }); RenderSelected(); _selected.SelectedIndex = Draft.Buttons.Count - 1;
            RenderAvailable(); RenderPreview();
            _notice.Text = $"{command.Name} adicionado. Clique em Salvar toolbox para aplicar.";
        }
        void RenderPreview()
        {
            previewButtons.Children.Clear(); previewButtons.Orientation = Draft.Vertical ? Orientation.Vertical : Orientation.Horizontal;
            previewButtons.MaxWidth = Draft.Vertical ? double.PositiveInfinity : Math.Max(48, Draft.MaximumWidth - 52) / Draft.ButtonScale;
            previewButtons.MaxHeight = Draft.Vertical ? Math.Max(48, Draft.MaximumHeight - 52) / Draft.ButtonScale : double.PositiveInfinity;
            previewButtons.LayoutTransform = new ScaleTransform(Draft.ButtonScale, Draft.ButtonScale);
            previewSurface.Background = ApplicationToolboxTheme.Background(Draft.BackgroundColor);
            PreviewButton("settings", "Configurar", null, false);
            foreach (var entry in Draft.Buttons)
            {
                var command = commands.FirstOrDefault(command => command.Id == entry.CommandId);
                PreviewButton(entry.CommandId, entry.Label.Length > 0 ? entry.Label : command?.Name ?? "Indisponível", command?.IconDataUrl, Draft.ShowLabels);
            }
        }
        void PreviewButton(string id, string name, string? icon, bool label)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7) };
            row.Children.Add(new Image { Source = CommandIconService.Image(id, icon), Width = 32, Height = 32 });
            if (label) row.Children.Add(new TextBlock { Text = name, MaxWidth = 125, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = ApplicationToolboxTheme.Foreground(Draft.BackgroundColor), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 3, 0) });
            previewButtons.Children.Add(row);
        }
        void Move(int offset)
        {
            var index = _selected.SelectedIndex; var next = index + offset;
            if (index < 0 || next < 0 || next >= Draft.Buttons.Count) return;
            var item = Draft.Buttons[index]; Draft.Buttons.RemoveAt(index); Draft.Buttons.Insert(next, item);
            RenderSelected(); _selected.SelectedIndex = next;
        }
    }

    private bool ValidateColor()
    {
        if (!_colorValid) _notice.Text = "Informe uma cor válida no formato #RRGGBB ou escolha uma das cores prontas.";
        return _colorValid;
    }

    private static ListBoxItem Row(ToolboxCommandOption? command, string name)
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.Children.Add(new Image { Source = CommandIconService.Image(command?.Id ?? "workflow", command?.IconDataUrl), Width = 28, Height = 28, Margin = new Thickness(0, 0, 8, 0) });
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(label, 1); content.Children.Add(label);
        return new ListBoxItem { Content = content, Tag = command, ToolTip = command?.Description, Padding = new Thickness(6), Opacity = command?.Enabled == false ? .55 : 1 };
    }
    private static void Slider(Panel panel, string label, double min, double max, double step, double value, Action<double> changed, Func<double, string> format)
    {
        var caption = new TextBlock { Text = label + ": " + format(value), Margin = new Thickness(0, 8, 0, 4) };
        panel.Children.Add(caption);
        var slider = new System.Windows.Controls.Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step,
            SmallChange = step, LargeChange = step * 2, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 12, 6) };
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, _) => { caption.Text = label + ": " + format(slider.Value); changed(slider.Value); };
        panel.Children.Add(slider);
    }
    private static void Text(Panel panel, string text, int size) => panel.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6) });
    private static Button Add(Panel panel, string label, Action action)
    {
        var button = new Button { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 3, 6, 3) };
        button.Click += (_, _) => action(); panel.Children.Add(button); return button;
    }
}
