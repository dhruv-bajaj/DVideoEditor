using System.Windows;
using System.Windows.Controls;

namespace Luma;

public partial class Editor
{
    GridLength lastMediaWidth = new(254);
    GridLength lastInspectorWidth = new(235);

    void ToggleMediaPane(object sender, RoutedEventArgs e){
        TogglePane(MediaPanel, MediaColumn, 208, ref lastMediaWidth);
        FitStudioPanels();
        HighlightTools();
    }

    void ToggleInspectorPane(object sender, RoutedEventArgs e){
        TogglePane(InspectorPanel, InspectorColumn, 172, ref lastInspectorWidth);
        FitStudioPanels();
    }

    static void TogglePane(Border panel, ColumnDefinition column, double minimum, ref GridLength saved)
    {
        if (panel.Visibility == Visibility.Visible)
        {
            saved = column.Width;
            panel.Visibility = Visibility.Collapsed;
            column.MinWidth = 0;
            column.MaxWidth = 0;
            column.Width = new GridLength(0);
        }
        else
        {
            column.ClearValue(ColumnDefinition.MaxWidthProperty);
            column.MaxWidth = minimum == 208 ? 420 : 310;
            column.MinWidth = minimum;
            column.Width = saved;
            panel.Visibility = Visibility.Visible;
        }
    }
}
