using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Configurator;

internal static class ColumnFilterHeader
{
    internal static Button Create(string name, TableColumnViewSettings settings, RoutedEventHandler onClick)
    {
        var filter = settings?.FilterFor(name);
        var sorts = settings?.Sorts ?? Array.Empty<TableColumnSort>();
        int rank = Array.FindIndex(sorts, sort => sort.Column.Equals(name, StringComparison.OrdinalIgnoreCase));
        var button = new Button
        {
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            ToolTip = $"{name} · Фильтр и сортировка" + (filter != null ? " · Фильтр включён" : "") +
                (rank >= 0 ? $" · Приоритет сортировки {rank + 1}" : "")
        };
        button.SetResourceReference(FrameworkElement.StyleProperty, "ColumnFilterButton");
        AutomationProperties.SetName(button, $"{name} · Фильтр и сортировка");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0 0 H 12 L 7.5 5 V 10 L 4.5 8 V 5 Z"),
            Width = 12, Height = 10, Stretch = Stretch.Uniform,
            Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, filter == null ? "BrushTextSecondary" : "BrushAccent");
        content.Children.Add(icon);
        if (rank >= 0)
            content.Children.Add(new TextBlock
            {
                Text = sorts[rank].Direction == ListSortDirection.Ascending ? "↑" : "↓",
                Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
            });
        button.Content = content;
        button.Click += onClick;
        return button;
    }
}
