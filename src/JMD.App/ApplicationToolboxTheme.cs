using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JMD.Core;
using Control = System.Windows.Controls.Control;
using Border = System.Windows.Controls.Border;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace JMD.App;

internal static class ApplicationToolboxTheme
{
    public static SolidColorBrush Background(string color) => new((Color)ColorConverter.ConvertFromString(ApplicationToolboxPolicy.NormalizeColor(color)));

    public static Brush Foreground(string color)
    {
        var c = Background(color).Color;
        static double Linear(byte channel) => channel / 255d <= .04045 ? channel / 255d / 12.92 : Math.Pow((channel / 255d + .055) / 1.055, 2.4);
        var luminance = .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
        return luminance > .179 ? Brushes.Black : Brushes.White;
    }

    public static void Configure(Window window)
    {
        var surface = Background("#222936");
        var border = Background("#526177");
        var list = new Style(typeof(ListBox));
        list.Setters.Add(new Setter(Control.BackgroundProperty, surface));
        list.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        list.Setters.Add(new Setter(Control.BorderBrushProperty, border));
        list.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        window.Resources[typeof(ListBox)] = list;

        var item = new Style(typeof(ListBoxItem));
        item.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        item.Setters.Add(new Setter(Control.BackgroundProperty, surface));
        item.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        item.Setters.Add(new Setter(Control.TemplateProperty, Template(typeof(ListBoxItem))));
        item.Triggers.Add(State(UIElement.IsMouseOverProperty, Background("#344158")));
        item.Triggers.Add(State(ListBoxItem.IsSelectedProperty, Background("#245AA5")));
        window.Resources[typeof(ListBoxItem)] = item;

        var button = new Style(typeof(Button));
        button.Setters.Add(new Setter(Control.BackgroundProperty, Background("#344158")));
        button.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        button.Setters.Add(new Setter(Control.BorderBrushProperty, border));
        button.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        button.Setters.Add(new Setter(Control.TemplateProperty, Template(typeof(Button))));
        button.Triggers.Add(State(UIElement.IsMouseOverProperty, Background("#245AA5")));
        button.Triggers.Add(State(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Background("#194378")));
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45)); button.Triggers.Add(disabled);
        window.Resources[typeof(Button)] = button;

        var input = new Style(typeof(TextBox));
        input.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        input.Setters.Add(new Setter(Control.BackgroundProperty, surface));
        input.Setters.Add(new Setter(Control.BorderBrushProperty, border));
        input.Setters.Add(new Setter(TextBox.CaretBrushProperty, Brushes.White));
        input.Setters.Add(new Setter(TextBox.SelectionBrushProperty, Background("#245AA5")));
        window.Resources[typeof(TextBox)] = input;
    }

    public static Style OverlayButton(Brush foreground)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, Template(typeof(Button))));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Triggers.Add(State(UIElement.IsMouseOverProperty, Background(foreground == Brushes.Black ? "#CDD9E8" : "#344158")));
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45)); style.Triggers.Add(disabled);
        return style;
    }

    private static Trigger State(DependencyProperty property, Brush background)
    {
        var trigger = new Trigger { Property = property, Value = true };
        trigger.Setters.Add(new Setter(Control.BackgroundProperty, background));
        return trigger;
    }

    private static ControlTemplate Template(Type type)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        return new ControlTemplate(type) { VisualTree = border };
    }
}
