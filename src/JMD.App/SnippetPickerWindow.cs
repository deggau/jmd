using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JMD.Core;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace JMD.App;

internal sealed class SnippetPickerWindow : Window
{
    private readonly TextBox _search = new();
    private readonly ListBox _results = new();
    private readonly List<SnippetEntry> _snippets;
    private readonly Func<SnippetEntry, Window, SnippetEntry?> _editSnippet;
    private readonly Func<SnippetEntry, bool> _wasDeleted;

    public SnippetEntry? SelectedSnippet { get; private set; }

    public SnippetPickerWindow(IEnumerable<SnippetEntry> snippets, Func<SnippetEntry, Window, SnippetEntry?> editSnippet,
        Func<SnippetEntry, bool>? wasDeleted = null)
    {
        _snippets = snippets.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        _editSnippet = editSnippet;
        _wasDeleted = wasDeleted ?? (_ => false);
        Width = 600;
        Height = 400;
        MinWidth = 440;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        Topmost = true;
        Title = "Inserir texto salvo";

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20),
            Child = CreateContent()
        };

        _search.TextChanged += (_, _) => RefreshResults();
        _results.MouseDoubleClick += (_, _) => AcceptSelection();
        PreviewKeyDown += Picker_PreviewKeyDown;
        Loaded += (_, _) =>
        {
            FocusSearch();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(FocusSearch));
        };
        Activated += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(FocusSearch));
        RefreshResults();
    }

    private void FocusSearch()
    {
        if (!IsVisible) return;
        if (SnippetPickerFocusPolicy.ShouldActivateWindow(IsVisible, IsActive)) Activate();
        _search.Focus();
        Keyboard.Focus(_search);
        _search.CaretIndex = _search.Text.Length;
    }

    private UIElement CreateContent()
    {
        var panel = new DockPanel();
        var heading = new TextBlock
        {
            Text = "Inserir texto salvo",
            Foreground = Brushes.White,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        };
        WindowDragBehavior.Attach(this, heading);
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        var note = new TextBlock
        {
            Text = "Digite parte do título e pressione Enter",
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(note, Dock.Top);
        panel.Children.Add(note);
        _search.Height = 44;
        _search.Padding = new Thickness(12, 9, 12, 9);
        _search.FontSize = 15;
        _search.Background = new SolidColorBrush(Color.FromRgb(36, 39, 48));
        _search.Foreground = Brushes.White;
        _search.BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72));
        _search.CaretBrush = new SolidColorBrush(Color.FromRgb(180, 243, 106));
        _search.ToolTip = "Buscar pelo título";
        DockPanel.SetDock(_search, Dock.Top);
        panel.Children.Add(_search);
        _results.Background = Brushes.Transparent;
        _results.BorderThickness = new Thickness(0);
        _results.Margin = new Thickness(0, 10, 0, 0);
        _results.FocusVisualStyle = (Style)System.Windows.Application.Current.FindResource("AccentFocusCue");
        _results.ItemContainerStyle = (Style)System.Windows.Application.Current.FindResource("KeyboardListItemStyle");
        panel.Children.Add(_results);
        return panel;
    }

    private void RefreshResults()
    {
        var queryTerms = _search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _results.Items.Clear();
        foreach (var snippet in _snippets.Where(item => MatchesQuery(item.Title, queryTerms)))
        {
            var row = new DockPanel { LastChildFill = true };
            var edit = new System.Windows.Controls.Button
            {
                Content = "\uE70F",
                FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                FontSize = 13,
                Width = 34,
                Height = 32,
                Margin = new Thickness(4, 0, 3, 0),
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Color.FromRgb(48, 52, 62)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"Editar ‘{snippet.Title}’",
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            row.Children.Add(new TextBlock
            {
                Text = snippet.Title,
                Foreground = Brushes.White,
                FontSize = 14,
                Padding = new Thickness(10, 12, 10, 12),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var item = new ListBoxItem { Content = row, Tag = snippet, Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), Margin = new Thickness(0, 0, 0, 5) };
            edit.Click += (_, e) =>
            {
                e.Handled = true;
                var updated = _editSnippet(snippet, this);
                if (updated is null)
                {
                    if (_wasDeleted(snippet)) _snippets.RemoveAll(candidate => candidate.Id == snippet.Id);
                    RefreshResults();
                    FocusSearch();
                    return;
                }
                var index = _snippets.FindIndex(candidate => candidate.Id == updated.Id);
                if (index >= 0) _snippets[index] = updated;
                RefreshResults();
            };
            _results.Items.Add(item);
        }
        if (_results.Items.Count > 0) _results.SelectedIndex = 0;
    }

    private static bool MatchesQuery(string title, IReadOnlyList<string> queryTerms) =>
        queryTerms.Count == 0 || queryTerms.All(term => title.Contains(term, StringComparison.CurrentCultureIgnoreCase));

    private void Picker_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (_search.IsKeyboardFocusWithin || _results.IsKeyboardFocusWithin))
        {
            AcceptSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _search.IsKeyboardFocusWithin && _results.Items.Count > 0)
        {
            _results.SelectedIndex = 0;
            var firstItem = _results.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
            if (firstItem is not null)
            {
                firstItem.Focus();
                Keyboard.Focus(firstItem);
            }
            else
            {
                _results.Focus();
                Keyboard.Focus(_results);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up && _results.IsKeyboardFocusWithin && _results.SelectedIndex <= 0)
        {
            _search.Focus();
            Keyboard.Focus(_search);
            _search.CaretIndex = _search.Text.Length;
            e.Handled = true;
        }
    }

    private void AcceptSelection()
    {
        if (_results.SelectedItem is not ListBoxItem { Tag: SnippetEntry snippet }) return;
        SelectedSnippet = snippet;
        DialogResult = true;
        Close();
    }
}
