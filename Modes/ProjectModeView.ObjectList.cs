using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Configurator.Core.Architecture;
using Configurator.Core.Projects;

namespace Configurator;

public partial class ProjectModeView
{
    private static readonly PlcFilterOption AllPlcsOption = new("", "Все");
    private IProjectWorkspace _plcFilterWorkspace;
    private List<PlcFilterOption> _plcFilterOptions = new();
    private List<ObjectItem> _allClassObjects = new();
    private ObjectItem _overviewSelection;
    private int _unavailableClassCount;
    private bool _loadingAllClasses;

    private bool CanFilterObjects => _selectedClass != null && _configurationKind == ConfigurationKind.Class
        || _configurationKind == ConfigurationKind.AllClasses && _workspace != null;

    private async Task RefreshConfigurationLookupsAsync(string preferredConfigurationKey = null)
    {
        _onlineLookupOptionsService = null;
        _onlineLookupDatabaseKey = string.Empty;
        _plcFilterWorkspace = null;
        await LoadConfigurationValuesAsync(_configurationKind, preferredConfigurationKey);
        RefreshObjectList();
    }

    private void UpdateObjectFiltersVisibility()
    {
        if (ObjectFilters == null) return;
        ObjectFilters.Visibility = CanFilterObjects ? Visibility.Visible : Visibility.Collapsed;
        if (_configurationKind != ConfigurationKind.AllClasses && _allClassObjects.Count > 0) _allClassObjects = new();
        if (CanFilterObjects) _ = LoadPlcFilterOptionsAsync();
    }

    private async Task LoadPlcFilterOptionsAsync()
    {
        var workspace = _workspace;
        if (workspace == null || ReferenceEquals(workspace, _plcFilterWorkspace)) return;
        _plcFilterWorkspace = workspace;
        _plcFilterOptions = new() { AllPlcsOption };
        ObjectPlcFilter.ItemsSource = _plcFilterOptions;
        ObjectPlcFilter.Text = AllPlcsOption.Name;
        try
        {
            var schema = await workspace.GetSchemaAsync("dbo.PLC");
            if (schema?.Columns.Count is null or 0) schema = await workspace.GetSchemaAsync("dbo.PLCs");
            if (schema == null || !ReferenceEquals(workspace, _workspace) || !ReferenceEquals(workspace, _plcFilterWorkspace)) return;
            var key = schema.KeyColumns.FirstOrDefault() ?? "Record";
            var title = schema.Columns.Select(column => column.Name).FirstOrDefault(name =>
                name.Equals("NameL1", StringComparison.OrdinalIgnoreCase) || name.Equals("Name", StringComparison.OrdinalIgnoreCase)
                || name.Equals("DescriptionL1", StringComparison.OrdinalIgnoreCase)) ?? key;
            var options = new List<PlcFilterOption>();
            await foreach (var record in ReadObjectPagesAsync(workspace, schema.TableName))
            {
                if (!ReferenceEquals(workspace, _workspace) || !ReferenceEquals(workspace, _plcFilterWorkspace)) return;
                string value = GetRecordText(record, key);
                string name = GetRecordText(record, title);
                if (!string.IsNullOrWhiteSpace(value)) options.Add(new PlcFilterOption(value, string.IsNullOrWhiteSpace(name) ? value : name));
            }

            var text = ObjectPlcFilter.Text;
            _plcFilterOptions = options.OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            _plcFilterOptions.Insert(0, AllPlcsOption);
            ObjectPlcFilter.ItemsSource = _plcFilterOptions;
            ObjectPlcFilter.Text = text;
            ApplyInlineObjectFilters();
        }
        catch (Exception ex)
        {
            SessionTestLog.Trace("PLC-РЕЖИМ3", ex.ToString());
            if (ReferenceEquals(workspace, _plcFilterWorkspace)) _plcFilterWorkspace = null;
        }
    }

    private void ObjectFilterChanged(object sender, RoutedEventArgs e) => ApplyInlineObjectFilters();

    private static bool SortObjectsByRecord(ClassDefinition cls) =>
        cls?.Name?.ToUpperInvariant() is "STATUS" or "PROGRAM" or "STEP" or "MATRIX";

    private static long? ParseObjectRecord(string record) =>
        long.TryParse(record, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture,
            out var number) ? number : null;

    private static IEnumerable<ObjectItem> SortObjectItems(IEnumerable<ObjectItem> items, ClassDefinition cls)
    {
        bool byRecord = SortObjectsByRecord(cls);
        return items.OrderBy(item => byRecord ? item.RecordNumber ?? long.MaxValue : 0)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.PlcKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.RecordNumber);
    }

    private void RefreshObjectList()
    {
        UpdateObjectFiltersVisibility();
        if (!CanFilterObjects) return;
        ObjectList.ItemsSource = _configurationKind == ConfigurationKind.AllClasses
            ? _allClassObjects : BuildObjectNames(_objects, _selectedClass);
        ApplyInlineObjectFilters();
    }

    private void ApplyInlineObjectFilters()
    {
        if (ObjectNameFilter == null || ObjectPlcFilter == null || !CanFilterObjects ||
            ObjectList?.ItemsSource is not List<ObjectItem> objects) return;
        string search = ObjectNameFilter.Text.Trim();
        string plc = ObjectPlcFilter.Text.Trim();
        if (plc.Equals(AllPlcsOption.Name, StringComparison.OrdinalIgnoreCase)) plc = "";
        var pattern = search.Length == 0 ? null : new ObjectTextPattern(search, ignoreCase: true, prefix: true);
        var plcKeys = _plcFilterOptions.Where(option => option.Key.Length > 0 && (option.Name.StartsWith(plc, StringComparison.OrdinalIgnoreCase)
                || option.ToString().StartsWith(plc, StringComparison.OrdinalIgnoreCase)))
            .Select(option => option.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var view = CollectionViewSource.GetDefaultView(objects);
        view.Filter = pattern == null && plc.Length == 0 ? null : item =>
        {
            var entry = (ObjectItem)item;
            return (pattern == null || pattern.IsMatch(entry.Name)) &&
                (plc.Length == 0 || plcKeys.Contains(entry.PlcKey) || entry.PlcKey.StartsWith(plc, StringComparison.OrdinalIgnoreCase));
        };

        int visible = ObjectList.Items.Count;
        TxtObjectCount.Text = _configurationKind == ConfigurationKind.AllClasses && _loadingAllClasses ? "Загрузка…" : visible == objects.Count
            ? $"{visible} объектов" : $"{visible} из {objects.Count} объектов";
        if (_unavailableClassCount > 0 && _configurationKind == ConfigurationKind.AllClasses)
            TxtObjectCount.Text += $" · недоступно классов: {_unavailableClassCount}";
    }

    private async Task LoadAllClassObjectsAsync()
    {
        var workspace = _workspace;
        if (workspace == null) return;
        CancelLoad();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        ResetProgramTools();
        _configurationKind = ConfigurationKind.AllClasses;
        _objects = new();
        _allClassObjects = new();
        _overviewSelection = null;
        _unavailableClassCount = 0;
        _loadingAllClasses = true;
        BtnNewObject.IsEnabled = DeleteObjectItem.IsEnabled = DeleteConfigurationItem.IsEnabled = SaveItem.IsEnabled = false;
        ClearObjectEditor();
        TxtClassTitle.Text = "Все классы";
        RefreshObjectList();
        UpdateObjectFiltersVisibility();

        var classes = ConfigurationList.Items.OfType<ConfigurationItem>()
            .Select(item => item.Class).Where(cls => cls?.PrimaryStorage != null).ToArray();
        var objects = new List<ObjectItem>();
        int unavailable = 0;
        foreach (var cls in classes)
        {
            string table = cls.Name.Equals("Matrix", StringComparison.OrdinalIgnoreCase)
                ? "dbo.Matrix_List" : cls.PrimaryStorage.TableName;
            try
            {
                var schema = await workspace.GetSchemaAsync(table, ct);
                await foreach (var record in ReadObjectPagesAsync(workspace, table, ct))
                {
                    if (ct.IsCancellationRequested || !ReferenceEquals(workspace, _workspace)) return;
                    string plc = GetRecordText(record, "PLC");
                    string number = GetRecordText(record, "Record");
                    string name = ObjectNameColumns.Select(column => GetRecordText(record, column))
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                    name ??= string.IsNullOrWhiteSpace(plc) && string.IsNullOrWhiteSpace(number)
                        ? "Без имени" : $"Без имени · PLC={plc} · Record={number}";
                    objects.Add(new ObjectItem
                    {
                        Name = name,
                        RecordPrefix = FormatObjectRecordPrefix(cls, number),
                        RecordNumber = ParseObjectRecord(number),
                        PlcKey = plc,
                        SourceClass = cls,
                        OverviewIdentity = GetOverviewIdentity(record, schema),
                        OverviewRecord = record,
                        OverviewSchema = schema,
                        RowIndex = -1
                    });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                unavailable++;
                SessionTestLog.Trace("ОБЗОР-РЕЖИМ3", $"{cls.Name}: {ex}");
            }
        }

        if (ct.IsCancellationRequested || !ReferenceEquals(workspace, _workspace) ||
            _configurationKind != ConfigurationKind.AllClasses) return;
        _loadingAllClasses = false;
        _unavailableClassCount = unavailable;
        _allClassObjects = SortOverviewItems(objects);
        RefreshObjectList();
    }

    private static List<ObjectItem> SortOverviewItems(IEnumerable<ObjectItem> items) =>
        items.GroupBy(item => item.SourceClass).SelectMany(group => SortObjectItems(group, group.Key)).ToList();

    private ObjectItem SelectedOverviewItem =>
        _configurationKind == ConfigurationKind.AllClasses ? ObjectList.SelectedItem as ObjectItem : null;

    private ClassDefinition ObjectCardClass => SelectedOverviewItem?.SourceClass ?? _selectedClass;

    private void ShowOverviewObjectEditor()
    {
        ClearObjectEditor();
        if (SelectedOverviewItem is { OverviewSchema: { } schema, OverviewRecord: { } record } item)
        {
            try
            {
                _selectedRow = Infrastructure.Database.ClassArchitectureReader.CreateRows(schema, new[] { record }).Rows[0];
                BuildObjectEditor();
            }
            catch (Exception ex)
            {
                ShowActionFeedback($"Не удалось открыть «{item.Name}»: {Infrastructure.UserErrorMessage.Format(ex)}", isError: true);
            }
        }
        ApplyAuthorizationUi();
    }

    private void UpdateOverviewAfterSave(ObjectItem item, DataRow row, IReadOnlyDictionary<string, object> values)
    {
        foreach (var (name, value) in values)
            item.OverviewRecord.Values[name] = value == null || value == DBNull.Value
                ? null : System.Text.Json.JsonSerializer.SerializeToNode(value);
        item.OverviewIdentity = GetOverviewIdentity(item.OverviewRecord, item.OverviewSchema);
        item.Name = PickName(row, item.SourceClass);
        item.PlcKey = GetText("PLC");
        var record = GetText("Record");
        item.RecordPrefix = FormatObjectRecordPrefix(item.SourceClass, record);
        item.RecordNumber = ParseObjectRecord(record);
        _allClassObjects = SortOverviewItems(_allClassObjects);
        RefreshObjectListAfterSave(candidate => ReferenceEquals(candidate, item));
    }

    private void RefreshObjectListAfterSave(Func<ObjectItem, bool> matches)
    {

        _restoringObjectSelection = true;
        try
        {
            RefreshObjectList();
            var selected = ObjectList.Items.OfType<ObjectItem>().FirstOrDefault(matches);
            if (selected != null) ObjectList.SelectedItem = selected;
            else ClearObjectEditor();
        }
        finally { _restoringObjectSelection = false; }
        ApplyAuthorizationUi();
    }

    private void OpenClassFromOverview()
    {
        if (ObjectList.SelectedItem is not ObjectItem { SourceClass: { } sourceClass } item) return;
        var target = ConfigurationList.Items.OfType<ConfigurationItem>()
            .FirstOrDefault(entry => ReferenceEquals(entry.Class, sourceClass));
        if (target == null) return;
        _overviewSelection = item;
        ConfigurationList.SelectedItem = target;
        ConfigurationList.ScrollIntoView(target);
    }

    private void SelectOverviewObject(ClassDefinition cls)
    {
        var selection = _overviewSelection;
        _overviewSelection = null;
        if (!ReferenceEquals(selection?.SourceClass, cls)) return;
        var matches = ObjectList.Items.OfType<ObjectItem>().Where(item =>
            item.Name == selection.Name && item.PlcKey == selection.PlcKey).Take(2).ToArray();
        if (matches.Length != 1) return;
        ObjectList.SelectedItem = matches[0];
        ObjectList.ScrollIntoView(matches[0]);
    }

    private static IReadOnlyDictionary<string, object> GetOverviewIdentity(ProjectRecord record, ProjectTableSchema schema)
    {
        if (schema == null || !schema.HasStableKey) return new Dictionary<string, object>();
        var identity = ReadStableIdentity(record, schema);
        if (identity.Count != schema.KeyColumns.Count) identity.Clear();
        return identity;
    }

    private static async IAsyncEnumerable<ProjectRecord> ReadObjectPagesAsync(IProjectWorkspace workspace, string table,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (int page = 1; ; page++)
        {
            var result = await workspace.ReadPageAsync(new ProjectReadQuery { TableName = table, PageNumber = page, PageSize = 1000 }, ct);
            foreach (var record in result.Items) yield return record;
            if (result.Items.Count == 0 || page >= result.TotalPages) yield break;
            await Task.Yield();
        }
    }

    private static string GetRecordText(ProjectRecord record, string column)
    {
        if (record.Values.TryGetPropertyValue(column, out var value)) return value?.ToString() ?? "";
        return record.Values.FirstOrDefault(pair => pair.Key.Equals(column, StringComparison.OrdinalIgnoreCase)).Value?.ToString() ?? "";
    }

    private sealed record PlcFilterOption(string Key, string Name)
    {
        public override string ToString() => LookupOptionDisplayFormatter.FormatLabel(Key, Name);
    }
}
