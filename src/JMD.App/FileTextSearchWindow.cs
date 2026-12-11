using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JMD.Core;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ListBox = System.Windows.Controls.ListBox;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;

namespace JMD.App;

internal sealed class FileTextSearchWindow : Window
{
    private readonly TextBox _paths = new();
    private readonly TextBox _pattern = new();
    private readonly TextBox _query = new();
    private readonly CheckBox _ignoreCase = new();
    private readonly CheckBox _showLine = new();
    private readonly ListBox _results = new();
    private readonly TextBlock _status = new();

    public bool IgnoreCase => _ignoreCase.IsChecked == true;
    public bool ShowLine => _showLine.IsChecked == true;

    public FileTextSearchWindow(IEnumerable<string> initialPaths, bool ignoreCase, bool showLine)
    {
        Title = "Buscar texto em arquivos";
        Width = 820;
        Height = 620;
        MinWidth = 600;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        Topmost = true;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20),
            Child = BuildContent()
        };
        _paths.Text = string.Join(Environment.NewLine, initialPaths);
        _pattern.Text = "*.*";
        _ignoreCase.IsChecked = ignoreCase;
        _showLine.IsChecked = showLine;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
            else if (e.Key == Key.Enter && Keyboard.FocusedElement == _query) { e.Handled = true; _ = RunSearchAsync(); }
        };
        Loaded += (_, _) => { _query.Focus(); Keyboard.Focus(_query); };
    }

    private UIElement BuildContent()
    {
        var panel = new DockPanel();
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var close = MakeButton("Fechar", false);
        close.Click += (_, _) => DialogResult = false;
        var search = MakeButton("Buscar", true);
        search.Margin = new Thickness(8, 0, 0, 0);
        search.Click += async (_, _) => await RunSearchAsync();
        footer.Children.Add(close);
        footer.Children.Add(search);

        _status.Text = "Informe um caminho, o texto e o filtro de arquivos.";
        _status.Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167));
        _status.Margin = new Thickness(0, 9, 0, 0);
        DockPanel.SetDock(_status, Dock.Bottom);
        panel.Children.Add(_status);

        var heading = new TextBlock { Text = "Buscar texto em arquivos", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);

        var form = new StackPanel();
        DockPanel.SetDock(form, Dock.Top);
        panel.Children.Add(form);
        AddLabel(form, "Arquivo ou pasta (um caminho por linha)");
        _paths.Height = 56;
        _paths.AcceptsReturn = true;
        _paths.TextWrapping = TextWrapping.Wrap;
        _paths.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        StyleInput(_paths);
        form.Children.Add(_paths);

        var queryPattern = new Grid { Margin = new Thickness(0, 9, 0, 0) };
        queryPattern.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        queryPattern.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        queryPattern.ColumnDefinitions.Add(new ColumnDefinition());
        queryPattern.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        AddLabel(queryPattern, "Texto a pesquisar", 0);
        AddLabel(queryPattern, "Padrão de arquivos", 1);
        _query.Height = 38;
        _query.Margin = new Thickness(0, 20, 12, 0);
        _query.Padding = new Thickness(10, 7, 10, 7);
        _query.FontSize = 14;
        StyleInput(_query);
        Grid.SetRow(_query, 1);
        Grid.SetColumn(_query, 0);
        queryPattern.Children.Add(_query);
        _pattern.Height = 38;
        _pattern.Margin = new Thickness(0, 20, 0, 0);
        _pattern.Padding = new Thickness(10, 7, 10, 7);
        _pattern.FontSize = 14;
        _pattern.ToolTip = "Exemplos: *.cs ou *.txt;*.md";
        StyleInput(_pattern);
        Grid.SetRow(_pattern, 1);
        Grid.SetColumn(_pattern, 1);
        queryPattern.Children.Add(_pattern);
        form.Children.Add(queryPattern);

        var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        _ignoreCase.Content = "Ignorar maiúsculas/minúsculas";
        _ignoreCase.Foreground = Brushes.White;
        _ignoreCase.Margin = new Thickness(0, 0, 22, 0);
        _showLine.Content = "Mostrar linha encontrada";
        _showLine.Foreground = Brushes.White;
        options.Children.Add(_ignoreCase);
        options.Children.Add(_showLine);
        form.Children.Add(options);

        _results.Background = Brushes.Transparent;
        _results.BorderThickness = new Thickness(0);
        _results.Margin = new Thickness(0, 10, 0, 0);
        _results.Foreground = Brushes.White;
        _results.FocusVisualStyle = (Style)Application.Current.FindResource("AccentFocusCue");
        _results.ItemContainerStyle = (Style)Application.Current.FindResource("KeyboardListItemStyle");
        panel.Children.Add(_results);
        return panel;
    }

    private async Task RunSearchAsync()
    {
        var query = _query.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            _status.Text = "Digite o texto que deseja encontrar.";
            _query.Focus();
            return;
        }
        var paths = _paths.Text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (paths.Length == 0)
        {
            _status.Text = "Informe ou cole o caminho de um arquivo ou pasta.";
            _paths.Focus();
            return;
        }

        _status.Text = "Pesquisando arquivos…";
        _results.ItemsSource = null;
        try
        {
            var result = await Task.Run(() => FileTextSearch.Search(paths, _pattern.Text, query, IgnoreCase, ShowLine));
            _results.ItemsSource = result.Matches.Select(match => match.LineNumber is { } line
                ? $"{match.FilePath} ({line}): {match.LineText}"
                : match.FilePath).ToArray();
            var summary = $"{result.Matches.Count} ocorrência(s) em {result.FilesScanned} arquivo(s).";
            if (result.Truncated) summary += $" Limite de {FileTextSearch.MaximumMatches} resultados atingido.";
            if (result.Errors.Count > 0) summary += $" {result.Errors.Count} caminho(s)/arquivo(s) não puderam ser lidos.";
            _status.Text = summary;
            if (result.Matches.Count == 0 && result.Errors.Count == 0) _status.Text = $"Nenhum resultado em {result.FilesScanned} arquivo(s).";
        }
        catch (Exception exception)
        {
            _status.Text = $"A pesquisa falhou: {exception.Message}";
        }
    }

    private static void AddLabel(Panel parent, string text)
        => parent.Children.Add(new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(180, 185, 196)), FontSize = 12, Margin = new Thickness(0, 0, 0, 5) });

    private static void AddLabel(Grid parent, string text, int column)
    {
        var label = new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(180, 185, 196)), FontSize = 12 };
        Grid.SetColumn(label, column);
        parent.Children.Add(label);
    }

    private static void StyleInput(TextBox input)
    {
        input.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48));
        input.Foreground = Brushes.White;
        input.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        input.CaretBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106));
    }

    private static Button MakeButton(string text, bool primary) => new()
    {
        Content = text,
        Padding = new Thickness(14, 7, 14, 7),
        Background = primary ? new SolidColorBrush(Color.FromRgb(180, 243, 106)) : new SolidColorBrush(Color.FromRgb(42, 45, 53)),
        Foreground = primary ? new SolidColorBrush(Color.FromRgb(23, 25, 31)) : Brushes.White,
        BorderThickness = new Thickness(0),
        FocusVisualStyle = (Style)Application.Current.FindResource(primary ? "DarkFocusCue" : "AccentFocusCue")
    };
}
