using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using JMD.Core;

namespace JMD.App;

internal sealed partial class FileTextSearchWindow : Window
{
    private CancellationTokenSource? _searchCancellation;
    private IReadOnlyList<SearchFileGroup> _fileGroups = [];
    private bool _expanded;
    private double _normalWidth;
    private double _normalHeight;
    private double _normalLeft;
    private double _normalTop;

    public bool IgnoreCase => _ignoreCase.IsChecked == true;
    public bool ShowLine => _showLine.IsChecked == true;
    public bool IncludeSubdirectories => _includeSubdirectories.IsChecked == true;

    public FileTextSearchWindow(IEnumerable<string> initialPaths, string? initialQuery, bool ignoreCase, bool showLine, bool includeSubdirectories)
    {
        InitializeComponent();
        WindowDragBehavior.Attach(this, _heading);
        _paths.Text = string.Join(Environment.NewLine, initialPaths);
        _query.Text = initialQuery ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(_paths.Text))
            _status.Text = "Caminhos preenchidos pelo contexto atual. Confira a lista e digite o texto da busca.";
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

    private void ToggleExpanded_Click(object sender, RoutedEventArgs e)
    {
        if (!_expanded) { _normalWidth = Width; _normalHeight = Height; _normalLeft = Left; _normalTop = Top; }
        _expanded = !_expanded;
        Width = _expanded ? SystemParameters.WorkArea.Width : _normalWidth;
        Height = _expanded ? SystemParameters.WorkArea.Height : _normalHeight;
        Left = _expanded ? SystemParameters.WorkArea.Left : _normalLeft;
        Top = _expanded ? SystemParameters.WorkArea.Top : _normalTop;
        _expandButton.Content = _expanded ? "Restaurar tamanho" : "Expandir resultados";
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Adicionar pasta à busca", Multiselect = true };
        if (picker.ShowDialog(this) != true) return;
        var paths = _paths.Text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _paths.Text = string.Join(Environment.NewLine, paths.Concat(picker.FolderNames).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await RunSearchAsync();
    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void CancelSearch_Click(object sender, RoutedEventArgs e) => _searchCancellation?.Cancel();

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
        _fileGroups = [];
        _resultFilter.Clear();
        ApplyResultFilter();
        _emptyState.Text = "Buscando arquivos…";
        _errorsPanel.Visibility = Visibility.Collapsed;
        _errorsPanel.IsExpanded = false;
        _errors.Clear();
        _searchButton.IsEnabled = false;
        _cancelButton.Visibility = Visibility.Visible;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = true;
        _searchCancellation = new CancellationTokenSource();
        var cancellationToken = _searchCancellation.Token;
        var acceptingProgress = true;
        var progress = new Progress<FileTextSearchProgress>(state =>
        {
            if (!acceptingProgress) return;
            if (state.FilesDiscovered > 0)
            {
                _progress.IsIndeterminate = false;
                _progress.Maximum = state.FilesDiscovered;
                _progress.Value = Math.Min(state.FilesScanned, state.FilesDiscovered);
            }
            _status.Text = state.CurrentFile is null
                ? $"Localizando arquivos… {state.FilesDiscovered} encontrado(s)."
                : $"Pesquisando {state.FilesScanned}/{state.FilesDiscovered}: {Path.GetFileName(state.CurrentFile)}";
            _status.ToolTip = state.CurrentFile;
        });
        try
        {
            var result = await Task.Run(() => FileTextSearch.Search(paths, pattern, query, ignoreCase, showLine, includeSubdirectories, cancellationToken, progress), cancellationToken);
            acceptingProgress = false;
            _fileGroups = result.Matches.GroupBy(match => match.FilePath, StringComparer.OrdinalIgnoreCase)
                .Select(group => new SearchFileGroup(Path.GetFullPath(group.Key), group.ToArray())).ToArray();
            ApplyResultFilter();
            var summary = $"{result.Matches.Count} resultado(s) em {_fileGroups.Count} arquivo(s) · {result.FilesScanned} arquivo(s) processado(s).";
            if (result.Truncated) summary += $" Limite de {FileTextSearch.MaximumMatches} resultados atingido.";
            if (result.Errors.Count > 0)
            {
                summary += $" {result.Errors.Count} erro(s); consulte os detalhes acima.";
                _errorsPanel.Header = $"Arquivos ou caminhos com erro ({result.Errors.Count}) · a busca continuou nos demais";
                _errors.Text = string.Join(Environment.NewLine + Environment.NewLine, result.Errors);
                _errorsPanel.Visibility = Visibility.Visible;
            }
            _status.Text = summary;
            if (result.Matches.Count == 0)
                _emptyState.Text = "Nenhum resultado. Confira o texto, os tipos de arquivo e a opção de incluir subpastas.";
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Busca cancelada.";
            _emptyState.Text = "Busca cancelada. Ajuste os campos e busque novamente.";
        }
        catch (Exception exception)
        {
            _status.Text = $"A pesquisa falhou: {exception.Message}";
            _emptyState.Text = "Não foi possível concluir a busca.";
        }
        finally
        {
            acceptingProgress = false;
            _status.ToolTip = null;
            _searchCancellation?.Dispose();
            _searchCancellation = null;
            _searchButton.IsEnabled = true;
            _cancelButton.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Collapsed;
        }
    }

    private void ResultFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        // TextChanged can run while InitializeComponent is still creating the controls.
        if (_results is not null && _emptyState is not null) ApplyResultFilter();
    }

    private void ApplyResultFilter()
    {
        var selectedPath = (_results.SelectedItem as SearchFileGroup)?.Path;
        var filter = _resultFilter.Text.Trim();
        var visible = _fileGroups.Where(group => group.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        _results.ItemsSource = visible;
        _fileCount.Text = filter.Length == 0
            ? $"Arquivos encontrados ({visible.Length})"
            : $"Arquivos: {visible.Length} de {_fileGroups.Count}";
        _emptyState.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _emptyState.Text = _fileGroups.Count == 0
            ? "Os arquivos encontrados aparecerão aqui."
            : "Nenhum arquivo corresponde ao filtro. Apague ou altere o filtro acima.";
        _results.SelectedItem = visible.FirstOrDefault(group => group.Path == selectedPath) ?? visible.FirstOrDefault();
        if (visible.Length == 0) ShowSelectedFile();
    }

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedFile();

    private void ShowSelectedFile()
    {
        var group = _results.SelectedItem as SearchFileGroup;
        _fileActions.IsEnabled = group is not null;
        _selectedName.Text = group?.Name ?? "Selecione um arquivo";
        _selectedPath.Text = group?.Path ?? string.Empty;
        _occurrenceCount.Text = group is null
            ? "Os trechos do arquivo selecionado aparecerão abaixo."
            : $"{group.Matches.Count} resultado(s) neste arquivo · selecione o texto para copiar.";
        _occurrences.ItemsSource = group?.Matches.Select(match => new SearchOccurrence(
            match.ColumnName is not null
                ? $"Registro {match.LineNumber} · Coluna {match.ColumnName}{(match.IsDeleted ? " · Excluído" : string.Empty)}"
                : match.LineNumber is { } line ? $"Linha {line}" : "Texto encontrado no arquivo",
            match.LineText ?? "Ative ‘Mostrar trechos encontrados’ e busque novamente para visualizar as linhas.")).ToArray();
        if (_occurrences.Items.Count > 0) _occurrences.ScrollIntoView(_occurrences.Items[0]);
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e) => OpenSelectedFile(showInFolder: false);
    private void ShowInFolder_Click(object sender, RoutedEventArgs e) => OpenSelectedFile(showInFolder: true);

    private void OpenSelectedFile(bool showInFolder)
    {
        if (_results.SelectedItem is not SearchFileGroup group) return;
        try
        {
            if (!File.Exists(group.Path)) throw new FileNotFoundException("O arquivo foi movido, removido ou não está acessível.", group.Path);
            var startInfo = showInFolder
                ? new ProcessStartInfo("explorer.exe", $"/select,\"{group.Path}\"") { UseShellExecute = true }
                : new ProcessStartInfo(group.Path) { UseShellExecute = true };
            using var process = Process.Start(startInfo);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _status.Text = $"Não foi possível {(showInFolder ? "mostrar na pasta" : "abrir")} {group.Name}: {exception.Message}";
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (_results.SelectedItem is not SearchFileGroup group) return;
        try
        {
            System.Windows.Clipboard.SetText(group.Path);
            _status.Text = $"Caminho copiado: {group.Path}";
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            _status.Text = "Não foi possível copiar agora. Selecione o caminho acima e use Ctrl+C.";
        }
    }

    private sealed record SearchFileGroup(string Path, IReadOnlyList<FileTextSearchMatch> Matches)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public string Directory => System.IO.Path.GetDirectoryName(Path) ?? Path;
        public string CountLabel => $"{Matches.Count} resultado(s)";
    }

    private sealed record SearchOccurrence(string Location, string Preview);
}
