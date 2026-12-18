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
using TreeView = System.Windows.Controls.TreeView;
using TreeViewItem = System.Windows.Controls.TreeViewItem;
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
    private readonly CheckBox _includeSubdirectories = new();
    private readonly TreeView _results = new();
    private readonly TextBlock _status = new();
    private readonly System.Windows.Controls.ProgressBar _progress = new() { Minimum = 0, Maximum = 100, Height = 5, Visibility = Visibility.Collapsed };
    private Button _searchButton = null!;
    private Button _cancelButton = null!;
    private CancellationTokenSource? _searchCancellation;
    private bool _expanded;
    private double _normalWidth = 820;
    private double _normalHeight = 620;
    private double _normalLeft;
    private double _normalTop;

    public bool IgnoreCase => _ignoreCase.IsChecked == true;
    public bool ShowLine => _showLine.IsChecked == true;
    public bool IncludeSubdirectories => _includeSubdirectories.IsChecked == true;

    public FileTextSearchWindow(IEnumerable<string> initialPaths, string? initialQuery, bool ignoreCase, bool showLine, bool includeSubdirectories)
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
        _query.Text = initialQuery ?? string.Empty;
        _pattern.Text = "*.*";
        _ignoreCase.IsChecked = ignoreCase;
        _showLine.IsChecked = showLine;
        _includeSubdirectories.IsChecked = includeSubdirectories;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
            else if (e.Key == Key.Enter && Keyboard.FocusedElement == _query) { e.Handled = true; _ = RunSearchAsync(); }
        };
        Loaded += (_, _) => { _query.Focus(); Keyboard.Focus(_query); };
        Closing += (_, _) => _searchCancellation?.Cancel();
    }

    private UIElement BuildContent()
    {
        var panel = new DockPanel();
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var close = MakeButton("Fechar", false);
        close.Click += (_, _) => DialogResult = false;
        _searchButton = MakeButton("Buscar", true);
        _searchButton.Margin = new Thickness(8, 0, 0, 0);
        _searchButton.Click += async (_, _) => await RunSearchAsync();
        _cancelButton = MakeButton("Cancelar busca", false);
        _cancelButton.Margin = new Thickness(8, 0, 0, 0);
        _cancelButton.Visibility = Visibility.Collapsed;
        _cancelButton.Click += (_, _) => _searchCancellation?.Cancel();
        footer.Children.Add(close);
        footer.Children.Add(_cancelButton);
        footer.Children.Add(_searchButton);

        _status.Text = "Informe um caminho, o texto e o filtro de arquivos.";
        _status.Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167));
        _status.Margin = new Thickness(0, 9, 0, 0);
        DockPanel.SetDock(_status, Dock.Bottom);
        panel.Children.Add(_status);
        _progress.Margin = new Thickness(0, 8, 0, 0);
        _progress.Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106));
        _progress.Background = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        DockPanel.SetDock(_progress, Dock.Bottom);
        panel.Children.Add(_progress);

        var heading = new TextBlock { Text = "Buscar Textos em arquivos", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12), Cursor = System.Windows.Input.Cursors.SizeAll };
        WindowDragBehavior.Attach(this, heading);
        var expand = MakeButton("Expandir resultados", false);
        expand.Margin = new Thickness(0, 0, 0, 12);
        expand.Click += (_, _) =>
        {
            if (!_expanded) { _normalWidth = Width; _normalHeight = Height; _normalLeft = Left; _normalTop = Top; }
            _expanded = !_expanded;
            Width = _expanded ? SystemParameters.WorkArea.Width : _normalWidth;
            Height = _expanded ? SystemParameters.WorkArea.Height : _normalHeight;
            Left = _expanded ? SystemParameters.WorkArea.Left : _normalLeft;
            Top = _expanded ? SystemParameters.WorkArea.Top : _normalTop;
            expand.Content = _expanded ? "Restaurar tamanho" : "Expandir resultados";
        };
        var headingRow = new DockPanel();
        DockPanel.SetDock(expand, Dock.Right);
        headingRow.Children.Add(expand);
        headingRow.Children.Add(heading);
        DockPanel.SetDock(headingRow, Dock.Top);
        panel.Children.Add(headingRow);

        var form = new StackPanel();
        DockPanel.SetDock(form, Dock.Top);
        panel.Children.Add(form);
        AddLabel(form, "Texto a pesquisar");
        _query.Height = 38;
        _query.Margin = new Thickness(0, 0, 0, 0);
        _query.Padding = new Thickness(10, 7, 10, 7);
        _query.FontSize = 14;
        StyleInput(_query);
        form.Children.Add(_query);

        AddLabel(form, "Arquivos ou pastas (um caminho por linha)");
        _paths.Height = 56;
        _paths.Margin = new Thickness(0, 0, 0, 0);
        _paths.AcceptsReturn = true;
        _paths.TextWrapping = TextWrapping.Wrap;
        _paths.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        StyleInput(_paths);
        form.Children.Add(_paths);

        AddLabel(form, "Padrão de arquivos");
        _pattern.Height = 38;
        _pattern.Margin = new Thickness(0, 0, 0, 0);
        _pattern.Padding = new Thickness(10, 7, 10, 7);
        _pattern.FontSize = 14;
        _pattern.ToolTip = "Exemplos: *.cs ou *.txt;*.md";
        StyleInput(_pattern);
        form.Children.Add(_pattern);

        var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        _ignoreCase.Content = "Ignorar maiúsculas/minúsculas";
        _ignoreCase.Foreground = Brushes.White;
        _ignoreCase.Margin = new Thickness(0, 0, 22, 0);
        _showLine.Content = "Mostrar linha encontrada";
        _showLine.Foreground = Brushes.White;
        options.Children.Add(_ignoreCase);
        options.Children.Add(_showLine);
        _includeSubdirectories.Content = "Incluir subpastas";
        _includeSubdirectories.Foreground = Brushes.White;
        _includeSubdirectories.Margin = new Thickness(22, 0, 22, 0);
        _includeSubdirectories.IsChecked = true;
        options.Children.Add(_includeSubdirectories);
        form.Children.Add(options);

        _results.Background = Brushes.Transparent;
        _results.BorderThickness = new Thickness(0);
        _results.Margin = new Thickness(0, 10, 0, 0);
        _results.Foreground = Brushes.White;
        _results.FocusVisualStyle = (Style)Application.Current.FindResource("AccentFocusCue");
        panel.Children.Add(_results);
        return panel;
    }

    private async Task RunSearchAsync()
    {
        if (_searchCancellation is not null) return;
        var query = _query.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            _status.Text = "Digite o texto que deseja encontrar.";
            _query.Focus();
            return;
        }
        var paths = _paths.Text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var pattern = _pattern.Text;
        var ignoreCase = IgnoreCase;
        var showLine = ShowLine;
        var includeSubdirectories = IncludeSubdirectories;
        if (paths.Length == 0)
        {
            _status.Text = "Informe ou cole o caminho de um arquivo ou pasta.";
            _paths.Focus();
            return;
        }

        _status.Text = "Preparando busca…";
        _results.ItemsSource = null;
        _searchButton.IsEnabled = false;
        _cancelButton.Visibility = Visibility.Visible;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = true;
        _searchCancellation = new CancellationTokenSource();
        var cancellationToken = _searchCancellation.Token;
        var progress = new Progress<FileTextSearchProgress>(state =>
        {
            if (state.FilesDiscovered > 0)
            {
                _progress.IsIndeterminate = false;
                _progress.Maximum = state.FilesDiscovered;
                _progress.Value = Math.Min(state.FilesScanned, state.FilesDiscovered);
            }
            _status.Text = state.CurrentFile is null
                ? $"Localizando arquivos… {state.FilesDiscovered} encontrado(s)."
                : $"Pesquisando {state.FilesScanned}/{state.FilesDiscovered}: {System.IO.Path.GetFileName(state.CurrentFile)}";
        });
        try
        {
            var result = await Task.Run(() => FileTextSearch.Search(paths, pattern, query, ignoreCase, showLine, includeSubdirectories, cancellationToken, progress), cancellationToken);
            _results.Items.Clear();
            foreach (var group in result.Matches.GroupBy(match => match.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                var occurrences = group.ToArray();
                var first = occurrences[0];
                var label = System.IO.Path.GetFileName(group.Key);
                var preview = $"  {FormatMatch(first)}";
                var root = new TreeViewItem { Header = MakeSelectableText($"{label}{preview}", true), IsExpanded = false };
                root.ToolTip = group.Key;
                foreach (var match in occurrences.Skip(1))
                    root.Items.Add(MakeSelectableText(FormatMatch(match), false));
                _results.Items.Add(root);
            }
            var summary = $"{result.Matches.Count} ocorrência(s) em {result.FilesScanned} arquivo(s).";
            if (result.Truncated) summary += $" Limite de {FileTextSearch.MaximumMatches} resultados atingido.";
            if (result.Errors.Count > 0) summary += $" {result.Errors.Count} caminho(s)/arquivo(s) não puderam ser lidos.";
            _status.Text = summary;
            if (result.Matches.Count == 0 && result.Errors.Count == 0) _status.Text = $"Nenhum resultado em {result.FilesScanned} arquivo(s).";
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Busca cancelada.";
        }
        catch (Exception exception)
        {
            _status.Text = $"A pesquisa falhou: {exception.Message}";
        }
        finally
        {
            _searchCancellation?.Dispose();
            _searchCancellation = null;
            _searchButton.IsEnabled = true;
            _cancelButton.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Collapsed;
        }
    }

    private static string FormatMatch(FileTextSearchMatch match)
    {
        if (match.ColumnName is not null)
            return $"(registro {match.LineNumber}{(match.IsDeleted ? " · excluído" : string.Empty)}) {match.ColumnName}: {match.LineText}";
        return match.LineNumber is { } line ? $"({line}) {match.LineText}" : string.Empty;
    }

    private static TextBox MakeSelectableText(string text, bool bold)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            Padding = new Thickness(3, 2, 3, 2),
            IsTabStop = true,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        return box;
    }

    private static void AddLabel(Panel parent, string text)
        => parent.Children.Add(new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(180, 185, 196)), FontSize = 12, Margin = new Thickness(0, 0, 0, 5) });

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
