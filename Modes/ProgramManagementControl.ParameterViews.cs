using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Configurator;

public partial class ProgramManagementControl
{
    private readonly TableColumnViewSettings _programParameterView = new();
    private readonly TableColumnViewSettings _stepParameterView = new();
    private IReadOnlyList<ColumnInfo> _parameterViewColumns = Array.Empty<ColumnInfo>();
    private ParameterNameConverter _parameterViewNames;

    private bool IsParameterView(DataGrid grid) => ReferenceEquals(grid, ProgramParamsGrid) || ReferenceEquals(grid, StepParamsGrid);

    private TableColumnViewSettings ParameterViewSettings(DataGrid grid)
        => ReferenceEquals(grid, ProgramParamsGrid) ? _programParameterView : _stepParameterView;

    private void LoadParameterViews(DataTable table, IReadOnlyList<ColumnInfo> columns)
    {
        _parameterViewNames = _parameterTypes.Count == 0 ? null : new ParameterNameConverter(_parameterTypes);
        _parameterViewColumns = _parameterViewNames == null ? columns : columns.Select(column =>
            column.Name.Equals("Type", StringComparison.OrdinalIgnoreCase)
                ? new ColumnInfo { Name = column.Name, DataType = "nvarchar" } : column).ToArray();
        BindParameterView(ProgramParamsGrid, table);
        BindParameterView(StepParamsGrid, table);
    }

    private void ConfigureParameterHeader(DataGrid grid, DataGridColumn column, string name)
    {
        if (!_parameterViewColumns.Any(info => info.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        column.SortMemberPath = name;
        column.Header = ColumnFilterHeader.Create(name, ParameterViewSettings(grid), (_, _) => EditParameterView(grid, name));
    }

    private void EditParameterView(DataGrid grid, string name)
    {
        if (_loading || _contextChangePending || grid.ItemsSource is not DataView view) return;
        var column = _parameterViewColumns.FirstOrDefault(info => info.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (column == null) return;
        var settings = ParameterViewSettings(grid);
        bool program = ReferenceEquals(grid, ProgramParamsGrid);
        var values = view.Table.AsEnumerable().Where(row => IsParameterInScope(row, program))
            .Select(row => TableFilter.FormatInput(ReadParameterViewValue(row, name)));
        var dialog = new TableFilterWindow(column, settings.FilterFor(name), settings.SortFor(name), values)
        {
            Owner = Window.GetWindow(this)
        };
        if (dialog.ShowDialog() != true || _loading || _contextChangePending || !ReferenceEquals(grid.ItemsSource, view)) return;
        settings.Set(name, dialog.Result, dialog.Sort);
        BindParameterView(grid, view.Table);
    }

    private void ResetParameterView_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _contextChangePending || sender is not Button { Tag: string tag }) return;
        var grid = FindGrid(tag);
        if (grid.ItemsSource is not DataView view) return;
        ParameterViewSettings(grid).Clear();
        BindParameterView(grid, view.Table);
    }

    private void BindParameterView(DataGrid grid, DataTable table)
    {
        var row = (grid.SelectedItem as DataRowView)?.Row;
        bool program = ReferenceEquals(grid, ProgramParamsGrid);
        var settings = ParameterViewSettings(grid);
        var view = OfflineColumnView.Create(table, _parameterViewColumns, settings,
            candidate => IsParameterInScope(candidate, program), ReadParameterViewValue);
        grid.ItemsSource = view;
        foreach (var column in grid.Columns)
            if (!string.IsNullOrEmpty(column.SortMemberPath)) ConfigureParameterHeader(grid, column, column.SortMemberPath);
        if (row != null) grid.SelectedItem = view.Cast<DataRowView>().FirstOrDefault(candidate => ReferenceEquals(candidate.Row, row));
        (program ? ResetProgramParameterView : ResetStepParameterView).Visibility = settings.IsActive ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool IsParameterInScope(DataRow candidate, bool program)
        => candidate.RowState != DataRowState.Deleted &&
            int.TryParse(Convert.ToString(candidate["Step_Number"], CultureInfo.InvariantCulture), out int step)
            && (program ? step == 0 : step > 0);

    private object ReadParameterViewValue(DataRow candidate, string name)
    {
        var value = candidate[name];
        if (value == DBNull.Value || _parameterViewNames == null || !name.Equals("Type", StringComparison.OrdinalIgnoreCase)) return value;
        return _parameterViewNames.Convert(value, typeof(string), null, CultureInfo.InvariantCulture);
    }
}
