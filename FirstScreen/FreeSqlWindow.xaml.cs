using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Configurator.Infrastructure.Database;

namespace Configurator;

public partial class FreeSqlWindow : Window
{
    private readonly Func<string, string> _connectionString;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<(TextBox Value, CheckBox Null)> _fields = new();
    private int _catalogRequest;
    private bool _running;

    public FreeSqlWindow(Func<string, string> connectionString, IReadOnlyList<string> databases, string preferredDatabase = null)
    {
        _connectionString = connectionString;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.94);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.92);
        Closed += (_, _) => _lifetime.Cancel();
        foreach (var database in databases) CmbDatabase.Items.Add(database);
        CmbDatabase.SelectedItem = CmbDatabase.Items.Contains(preferredDatabase ?? "")
            ? preferredDatabase : CmbDatabase.Items.OfType<string>().FirstOrDefault();
    }

    internal void SetDatabaseAvailable(string database, bool available)
    {
        var existing = CmbDatabase.Items.OfType<string>().FirstOrDefault(name =>
            string.Equals(name, database, StringComparison.OrdinalIgnoreCase));
        if (available && existing == null)
        {
            CmbDatabase.Items.Add(database);
            if (CmbDatabase.SelectedItem == null) CmbDatabase.SelectedItem = database;
        }
        if (!available && existing != null)
        {
            CmbDatabase.Items.Remove(existing);
            if (CmbDatabase.SelectedItem == null && CmbDatabase.Items.Count > 0) CmbDatabase.SelectedIndex = 0;
        }
    }

    private async void DatabaseChanged(object sender, SelectionChangedEventArgs e) => await LoadCatalogAsync();

    private async void RefreshClicked(object sender, RoutedEventArgs e) => await LoadCatalogAsync();

    private async Task LoadCatalogAsync()
    {
        int request = ++_catalogRequest;
        Routines.ItemsSource = null;
        Results.Items.Clear();
        if (CmbDatabase.SelectedItem is not string database)
        {
            Status.Text = "Подключите базу проекта.";
            return;
        }

        Status.Text = "Загрузка списка…";
        try
        {
            var routines = await SqlRoutineCatalog.ReadAsync(_connectionString(database), database, _lifetime.Token);
            if (_lifetime.IsCancellationRequested || request != _catalogRequest) return;
            Routines.ItemsSource = routines;
            Status.Text = routines.Count == 0 ? "В базе нет доступных процедур и функций." : "Выберите процедуру или функцию.";
        }
        catch (Exception ex) when (!_lifetime.IsCancellationRequested)
        {
            if (request == _catalogRequest) Status.Text = ex.Message;
        }
        catch (Exception) when (_lifetime.IsCancellationRequested) { }
    }

    private void RoutineChanged(object sender, SelectionChangedEventArgs e)
    {
        _fields.Clear();
        ParameterFields.Children.Clear();
        Results.Items.Clear();
        var routine = Routines.SelectedItem as SqlRoutine;
        RunButton.IsEnabled = !_running && routine != null;
        if (routine == null) return;

        Status.Text = routine.Parameters.Count == 0 ? "Параметры отсутствуют." : "";
        foreach (var parameter in routine.Parameters)
        {
            var value = new TextBox { MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
            var useNull = new CheckBox { Content = "NULL", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            useNull.Checked += (_, _) => value.IsEnabled = false;
            useNull.Unchecked += (_, _) => value.IsEnabled = true;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var label = new Label { Content = parameter.Label, Target = value };
            DockPanel.SetDock(label, Dock.Top);
            DockPanel.SetDock(useNull, Dock.Right);
            row.Children.Add(label);
            row.Children.Add(useNull);
            row.Children.Add(value);
            ParameterFields.Children.Add(row);
            _fields.Add((value, useNull));
        }
    }

    private async void RunClicked(object sender, RoutedEventArgs e)
    {
        if (_running || CmbDatabase.SelectedItem is not string database || Routines.SelectedItem is not SqlRoutine routine) return;
        if (!UserAuthorizationService.Require(Permission.FreeSql)) return;
        var values = _fields.Select(field => field.Null.IsChecked == true ? null : field.Value.Text).ToArray();
        int request = _catalogRequest;
        _running = true;
        RunButton.IsEnabled = Selectors.IsEnabled = ParameterFields.IsEnabled = false;
        Results.Items.Clear();
        Status.Text = "Выполняется вызов…";
        try
        {
            var result = await SqlRoutineCatalog.InvokeAsync(_connectionString(database), database, routine, values, _lifetime.Token);
            if (_lifetime.IsCancellationRequested || request != _catalogRequest) return;
            foreach (var table in result.Tables)
            {
                Results.Items.Add(new TabItem
                {
                    Header = table.TableName,
                    Content = new DataGrid
                    {
                        ItemsSource = table.DefaultView, IsReadOnly = true, AutoGenerateColumns = true,
                        EnableRowVirtualization = true, EnableColumnVirtualization = true
                    }
                });
            }
            if (Results.Items.Count > 0) Results.SelectedIndex = 0;
            Status.Text = result.Truncated ? "Вызов завершён. Часть строк скрыта из-за ограничения вывода." : "Вызов завершён.";
        }
        catch (Exception ex) when (!_lifetime.IsCancellationRequested)
        {
            if (request == _catalogRequest) Status.Text = ex.Message;
        }
        catch (Exception) when (_lifetime.IsCancellationRequested) { }
        finally
        {
            _running = false;
            if (!_lifetime.IsCancellationRequested)
            {
                Selectors.IsEnabled = ParameterFields.IsEnabled = true;
                RunButton.IsEnabled = Routines.SelectedItem != null;
            }
        }
    }
}
