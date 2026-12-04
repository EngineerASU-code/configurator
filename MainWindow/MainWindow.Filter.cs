using System.Data;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Configurator.Core.Projects;

namespace Configurator;

public partial class MainWindow
{
    private readonly ConditionalWeakTable<ConfiguratorProject, Dictionary<string, TableColumnViewSettings>> _offlineColumnViews = new();

    private TableColumnViewSettings CurrentColumnView
    {
        get
        {
            if (!_isOfflineWorkspace) return _activeVm?.ColumnView;
            if (_openedLocalProject == null || _offlineCurrentTableName == null) return null;
            var tables = _offlineColumnViews.GetValue(_openedLocalProject, _ => new(StringComparer.OrdinalIgnoreCase));
            if (!tables.TryGetValue(_offlineCurrentTableName, out var settings))
                tables.Add(_offlineCurrentTableName, settings = new TableColumnViewSettings());
            return settings;
        }
    }

    private void ConfigureColumnHeader(DataGridColumn column, string name)
        => column.Header = ColumnFilterHeader.Create(name, CurrentColumnView, async (_, _) => await EditColumnViewAsync(name));

    private async Task EditColumnViewAsync(string name)
    {
        if (_currentMode != 1 || !UserAuthorizationService.Has(Permission.Mode1View)) return;
        var settings = CurrentColumnView;
        var columns = _isOfflineWorkspace ? _offlineCurrentColumns : _activeVm?.Columns;
        var column = columns?.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (settings == null || column == null) return;
        var oldFilter = settings.FilterFor(name);
        var oldSort = settings.SortFor(name);
        var table = _isOfflineWorkspace ? _offlineCurrentDataTable : (_rightPanel.DataTableGrid.ItemsSource as DataView)?.Table;
        var values = table?.AsEnumerable().Where(row => row.RowState != DataRowState.Deleted)
            .Select(row => TableFilter.FormatInput(row[column.Name])) ?? Enumerable.Empty<string>();
        Func<CancellationToken, Task<List<string>>> loadValues = null;
        if (!_isOfflineWorkspace && _activeVm is { } source && _connection != null)
        {
            var database = new DatabaseService(_connection.ToConnectionString(_activeDbName));
            var tableName = source.CurrentTable;
            loadValues = ct => database.GetDistinctColumnValuesAsync(tableName, column.Name, ct, TableFilter.FormatInput);
        }
        var window = new TableFilterWindow(column, oldFilter, oldSort, values, loadValues) { Owner = this };
        if (window.ShowDialog() != true || _currentMode != 1 || settings != CurrentColumnView ||
            !UserAuthorizationService.Has(Permission.Mode1View)) return;
        settings.Set(name, window.Result, window.Sort);
        if (_isOfflineWorkspace)
        {
            RefreshOfflineColumnView();
        }
        else if (_activeVm is { } vm)
        {
            int oldPage = vm.CurrentPage;
            vm.CurrentPage = 1;
            await LoadDataAsync();
            if (vm == _activeVm && settings == CurrentColumnView && _rightPanel.DataTableGrid.ItemsSource == null)
            {
                settings.Set(name, oldFilter, oldSort);
                vm.CurrentPage = oldPage;
                await LoadDataAsync();
            }
        }
    }

    private async void BtnResetColumnView_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMode != 1 || !UserAuthorizationService.Has(Permission.Mode1View) ||
            _rightPanel.DataTableGrid.ItemsSource is not DataView || CurrentColumnView is not { IsActive: true } settings)
            return;

        settings.Clear();
        if (_isOfflineWorkspace)
        {
            RefreshOfflineColumnView();
        }
        else if (_activeVm is { } vm)
        {
            vm.CurrentPage = 1;
            await LoadDataAsync();
        }
    }

    private void RefreshOfflineColumnView()
    {
        BindOfflineColumnView(_offlineCurrentDataTable);
        SetOfflineEditorButtons();
    }

    private void BindOfflineColumnView(DataTable table)
    {
        var settings = CurrentColumnView;
        var view = OfflineColumnView.Create(table, _offlineCurrentColumns, settings);
        _rightPanel.HasActiveColumnView = settings?.IsActive == true;
        _rightPanel.DataTableGrid.ItemsSource = view;
        foreach (var column in _rightPanel.DataTableGrid.Columns)
            ConfigureColumnHeader(column, column.SortMemberPath);
        view.ListChanged += (_, _) =>
        {
            if (ReferenceEquals(_rightPanel.DataTableGrid.ItemsSource, view)) UpdateOfflineTableCount();
        };
        UpdateOfflineTableCount();
    }

    private void UpdateOfflineTableCount()
    {
        if (_rightPanel.DataTableGrid.ItemsSource is not DataView view) return;
        int total = view.Table.Rows.Count;
        _rightPanel.PageInfo.Text = view.Count == total ? $"{total:N0} строк · локально" : $"{view.Count:N0} из {total:N0} строк · локально";
    }
}
