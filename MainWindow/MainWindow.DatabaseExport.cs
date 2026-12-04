using System.IO;
using System.Windows;
using System.Windows.Input;
using Configurator.Core.Projects;
using Configurator.Infrastructure;
using Microsoft.Win32;

namespace Configurator;

public partial class MainWindow
{
    private bool CanOpenDatabaseTools => _workspaceModeChosen && !_offlineSelectionRequired && _currentMode == 1;

    private void UpdateDatabaseExportAvailability()
    {
        if (MenuDatabaseExcel != null)
            MenuDatabaseExcel.IsEnabled = CanOpenDatabaseTools && (!_isOfflineWorkspace || _openedLocalProject != null);
        if (MenuDatabaseFreeSql != null)
            MenuDatabaseFreeSql.IsEnabled = CanOpenDatabaseTools && !_isOfflineWorkspace;
    }

    private async void MenuDatabaseExportExcel_Click(object sender, RoutedEventArgs e)
    {
        if (!CanOpenDatabaseTools || !UserAuthorizationService.Require(Permission.ExportData)) return;

        var offlineProject = _isOfflineWorkspace ? _openedLocalProject : null;
        if (_isOfflineWorkspace && offlineProject == null) return;
        var activeDatabases = offlineProject == null ? GetActiveDatabases() : null;
        var projectName = offlineProject?.Manifest.Name ??
            (activeDatabases.Contains(_selectedDbName, StringComparer.OrdinalIgnoreCase)
                ? _selectedDbName : activeDatabases.FirstOrDefault());
        if (string.IsNullOrWhiteSpace(projectName))
        {
            ModernDialog.Show(this, "Подключите базу или откройте локальный проект.", "Экспорт в Excel",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string connectionString = offlineProject == null ? _connection.ToConnectionString(projectName) : null;
        try
        {
            IReadOnlyList<DatabaseExcelExportService.TableInfo> tables;
            IsEnabled = false;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                if (offlineProject != null)
                {
                    CommitOfflineGridToProject();
                    tables = DatabaseExcelExportService.GetTables(new OfflineProjectDataSource(offlineProject));
                }
                else
                {
                    tables = await DatabaseExcelExportService.GetTablesAsync(connectionString);
                }
            }
            finally
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
            }

            if (tables.Count == 0)
            {
                ModernDialog.Show(this, "В проекте нет таблиц для экспорта.", "Экспорт в Excel",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var picker = new ExcelTableSelectionWindow(projectName, tables) { Owner = this };
            if (picker.ShowDialog() != true) return;

            var fileName = string.Concat(projectName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт таблиц в Excel",
                Filter = "Книга Excel (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                FileName = $"{fileName}_SchemaExport.xlsx",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) != true) return;

            IsEnabled = false;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                await Task.Run(() => offlineProject == null
                    ? DatabaseExcelExportService.ExportAsync(connectionString, picker.SelectedTables, dialog.FileName)
                    : DatabaseExcelExportService.ExportAsync(new OfflineProjectDataSource(offlineProject),
                        picker.SelectedTables, dialog.FileName));
            }
            finally
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
            }

            ModernDialog.Show(this, $"Экспортировано таблиц: {picker.SelectedTables.Count}\n{dialog.FileName}",
                "Экспорт в Excel", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ModernDialog.Show(this, $"Не удалось экспортировать таблицы.\n\n{UserErrorMessage.Format(ex)}",
                "Экспорт в Excel", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
