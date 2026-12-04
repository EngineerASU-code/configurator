using System.Windows;
using System.Windows.Controls;

namespace Configurator;

public partial class ExcelTableSelectionWindow : Window
{
    internal IReadOnlyList<DatabaseExcelExportService.TableInfo> SelectedTables { get; private set; }
        = Array.Empty<DatabaseExcelExportService.TableInfo>();

    internal ExcelTableSelectionWindow(string projectName, IReadOnlyList<DatabaseExcelExportService.TableInfo> tables)
    {
        InitializeComponent();
        ProjectName.Text = projectName;
        Tables.ItemsSource = tables;
        Tables.SelectAll();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => Tables.SelectAll();

    private void ClearSelection_Click(object sender, RoutedEventArgs e) => Tables.UnselectAll();

    private void Tables_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ExportButton.IsEnabled = Tables.SelectedItems.Count > 0;
        SelectionCount.Text = $"Выбрано {Tables.SelectedItems.Count} из {Tables.Items.Count}";
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var selected = Tables.SelectedItems.Cast<DatabaseExcelExportService.TableInfo>().ToHashSet();
        SelectedTables = Tables.Items.Cast<DatabaseExcelExportService.TableInfo>().Where(selected.Contains).ToArray();
        if (SelectedTables.Count > 0) DialogResult = true;
    }
}
