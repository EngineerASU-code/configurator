using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Configurator;

public partial class ProjectModeView
{

    private async Task RenderConfigurationObjectDetailsAsync(DataRow row, int generation)
    {
        ObjectEditor.Children.Clear();
        ObjectEditor.RowDefinitions.Clear();
        ObjectEditor.ColumnDefinitions.Clear();
        ObjectEditor.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (row == null) return;

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        IReadOnlyList<LookupOption> plcTypeOptions = Array.Empty<LookupOption>();
        if (_configurationKind == ConfigurationKind.Plc && row.Table.Columns.Contains("Type"))
        {
            try { plcTypeOptions = await LoadConfigurationPlcTypeOptionsAsync(); }
            catch { plcTypeOptions = Array.Empty<LookupOption>(); }
            if (generation != _objectDetailsGeneration || !ReferenceEquals(_selectedRow, row)) return;
        }
        int index = 0;
        foreach (DataColumn column in row.Table.Columns)
        {
            if (MainWindow.HideLanguageField(column.ColumnName)) continue;
            int rowIndex = index / 2;
            int columnIndex = index % 2;
            while (content.RowDefinitions.Count <= rowIndex)
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var field = new Grid { Margin = new Thickness(columnIndex == 0 ? 0 : 7, 0, columnIndex == 0 ? 7 : 0, 7) };
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.75, GridUnitType.Star) });
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            var label = new TextBlock
            {
                Text = column.ColumnName,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
                ToolTip = $"{column.ColumnName} · тип: {column.DataType.Name}"
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            field.Children.Add(label);

            FrameworkElement value;
            var currentValue = row.IsNull(column) ? "" : Convert.ToString(row[column]) ?? "";
            if (_configurationKind == ConfigurationKind.Plc && column.ColumnName.Equals("Type", StringComparison.OrdinalIgnoreCase)
                && CanUseTypeLookup(plcTypeOptions, currentValue))
            {
                var options = plcTypeOptions.ToList();
                if (column.AllowDBNull && !options.Any(option => string.IsNullOrEmpty(option.Key)))
                    options.Insert(0, new LookupOption { Key = "", Display = "(не задано)" });
                var combo = new ComboBox
                {
                    ItemsSource = options,
                    DisplayMemberPath = nameof(LookupOption.Display),
                    SelectedValuePath = nameof(LookupOption.Key),
                    SelectedValue = currentValue,
                    Height = 30,
                    Padding = new Thickness(6, 2, 6, 2),
                    IsEnabled = UserAuthorizationService.Has(Permission.ManageObjects),
                    Tag = column.ColumnName,
                    ToolTip = $"Type · справочник PLC ({plcTypeOptions.Count} знач.)"
                };
                combo.SelectionChanged += (_, _) =>
                {
                    if (!ReferenceEquals(_selectedRow, row)) return;
                    SaveItem.IsEnabled = UserAuthorizationService.Has(Permission.ManageObjects);
                    UpdateConfigurationTypePreview(row);
                };
                value = combo;
            }
            else
            {
                if (_configurationKind == ConfigurationKind.Plc && column.ColumnName.Equals("Type", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(currentValue))
                    AddLookupWarning(column.ColumnName, plcTypeOptions.Count == 0
                        ? $"Type={currentValue}: справочник PLC Type отсутствует или не содержит значений."
                        : $"Type={currentValue}: этого значения нет в справочнике PLC Type.");
                var box = new TextBox
                {
                    Text = currentValue,
                    Height = 30,
                    Padding = new Thickness(7, 3, 7, 3),
                    IsReadOnly = IsConfigurationIdentityField(column.ColumnName)
                        || !UserAuthorizationService.Has(Permission.ManageObjects),
                    IsTabStop = !IsConfigurationIdentityField(column.ColumnName)
                        && UserAuthorizationService.Has(Permission.ManageObjects),
                    Tag = column.ColumnName,
                    ToolTip = IsConfigurationIdentityField(column.ColumnName)
                        ? $"{column.ColumnName} · ключевое поле, изменение отключено"
                        : column.ColumnName.Equals("Type", StringComparison.OrdinalIgnoreCase)
                            ? "Справочник PLC Type не найден. Введите ключ вручную или проверьте источник справочника."
                            : $"{column.ColumnName} · тип: {column.DataType.Name}"
                };
                box.TextChanged += (_, _) =>
                {
                    if ((_configurationKind is ConfigurationKind.Plc or ConfigurationKind.Area)
                        && ReferenceEquals(_selectedRow, row))
                        SaveItem.IsEnabled = UserAuthorizationService.Has(Permission.ManageObjects);
                    if (_configurationKind == ConfigurationKind.Plc && ReferenceEquals(_selectedRow, row))
                        UpdateConfigurationTypePreview(row);
                };
                value = CreateCardFieldEditor(column, box);
            }
            value.SetResourceReference(Control.BackgroundProperty, "BrushPanel");
            value.SetResourceReference(Control.ForegroundProperty, "BrushText");
            value.SetResourceReference(Control.BorderBrushProperty, "BrushBorder");
            Grid.SetColumn(value, 1);
            field.Children.Add(value);
            Grid.SetColumn(field, columnIndex);
            Grid.SetRow(field, rowIndex);
            content.Children.Add(field);
            index++;
        }

        var section = new StackPanel();
        var heading = new TextBlock
        {
            Text = $"Основные данные · {index} полей",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 9)
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "BrushText");
        section.Children.Add(heading);
        section.Children.Add(content);
        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 9),
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = section
        };
        card.SetResourceReference(Border.BackgroundProperty, "BrushBase");
        card.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
        ObjectEditor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(card, 0);
        ObjectEditor.Children.Add(card);
        if (_configurationKind == ConfigurationKind.Plc)
            UpdateConfigurationTypePreview(row);
    }

    private bool IsConfigurationIdentityField(string fieldName) =>
        fieldName.Equals(_configurationKeyColumn, StringComparison.OrdinalIgnoreCase)
        || fieldName.Equals("Record", StringComparison.OrdinalIgnoreCase)
        || (_configurationKind == ConfigurationKind.Area && fieldName.Equals("AreaName", StringComparison.OrdinalIgnoreCase));

    private async Task<IReadOnlyList<LookupOption>> LoadConfigurationPlcTypeOptionsAsync()
    {
        if (_offlineProject != null)
        {
            var lookupField = new Core.Architecture.FieldDefinition
            {
                Name = "Type",
                LookupTable = "dbo.PLCType",
                LookupKeyField = "Record",
                LookupDisplayField = "Name"
            };
            return GetOfflineLookupOptions(lookupField, "PLC", _configurationTableName);
        }

        if (_connection == null || string.IsNullOrWhiteSpace(_selectedDatabase)) return Array.Empty<LookupOption>();
        var databaseKey = _connection.ToConnectionString(_selectedDatabase);
        if (_onlineLookupOptionsService == null || !_onlineLookupDatabaseKey.Equals(databaseKey, StringComparison.Ordinal))
        {
            _onlineLookupOptionsService = new LookupOptionsService(new DatabaseService(databaseKey));
            _onlineLookupDatabaseKey = databaseKey;
        }
        return await _onlineLookupOptionsService.TryGetAsync("PLC", _configurationTableName, "Type", default,
            "dbo.PLCType", "Record", "Name");
    }

    private async void RenderLookupObjectDetailsAsync()
    {
        int generation = ++_objectDetailsGeneration;
        var selectedRow = _selectedRow;
        var selectedClass = ObjectCardClass;
        _renderedOverviewRow = null;
        if (SelectedOverviewItem != null) SaveItem.IsEnabled = false;
        if (selectedRow == null) return;
        if (_configurationKind is ConfigurationKind.Plc or ConfigurationKind.Area)
        {
            await RenderConfigurationObjectDetailsAsync(selectedRow, generation);
            return;
        }
        if (selectedClass == null) return;
        bool IsCurrentRender() => generation == _objectDetailsGeneration
            && ReferenceEquals(_selectedRow, selectedRow)
            && ReferenceEquals(ObjectCardClass, selectedClass)
            && (_configurationKind is ConfigurationKind.Class or ConfigurationKind.AllClasses);
        bool offline = _offlineProject != null;
        if (!offline && (_connection == null || string.IsNullOrWhiteSpace(_selectedDatabase))) return;

        // One continuous editor column: every field remains visible and there are
        // no empty alternating group columns on wide screens.
        ObjectEditor.Children.Clear();
        ObjectEditor.RowDefinitions.Clear();
        ObjectEditor.ColumnDefinitions.Clear();
        ObjectEditor.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        TxtObjectName.Text = PickName(_selectedRow, selectedClass);
        TxtObjectMeta.Text = $"Класс: {selectedClass.Name}";
        TxtObjectContext.Text = string.Join("   ·   ", new[] { "PLC", "Area", "Record" }
            .Select(name => (Name: name, Value: GetText(name)))
            .Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .Select(field => $"{field.Name}: {field.Value}"));
        UpdateObjectTypePreviewFromEditors();
        bool unifiedLanguage = MainWindow.IsUnifiedLanguageEnabled;
        var actualFields = _selectedRow.Table.Columns.Cast<DataColumn>()
            .Where(c => !MainWindow.HideLanguageField(c.ColumnName))
            .Select(c => selectedClass.Fields.FirstOrDefault(f => f.Name.Equals(c.ColumnName, StringComparison.OrdinalIgnoreCase))
                         ?? new Core.Architecture.FieldDefinition { Name = c.ColumnName, DataType = c.DataType.Name, Group = "Прочее" })
            .ToList();

        var grouped = actualFields
            .Select(f => new LookupFieldItem(f, ResolveDisplayGroupForObject(selectedClass.Name, f.Name, f.Group)))
            .GroupBy(x => x.Group, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        bool isStep = selectedClass.Name.Equals("Step", StringComparison.OrdinalIgnoreCase);
        // Groups with no fields are omitted from the preview card.
        var orderedGroups = grouped
            .Where(g => g.Value.Count > 0)
            .Select(g => new { Key = g.Key, Items = g.Value })
            .OrderBy(g => ObjectGroupOrder(g.Key, isStep))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        LookupOptionsService lookups = null;
        if (!offline)
        {
            var databaseKey = (_connection?.ToConnectionString(_selectedDatabase) ?? string.Empty);
            if (_onlineLookupOptionsService == null || !_onlineLookupDatabaseKey.Equals(databaseKey, StringComparison.Ordinal))
            {
                _onlineLookupOptionsService = new LookupOptionsService(new DatabaseService(databaseKey));
                _onlineLookupDatabaseKey = databaseKey;
            }
            lookups = _onlineLookupOptionsService;
        }
        var signalFields = GetSignalLookupFields(selectedClass.PrimaryStorage?.TableName);
        var signalPickers = new List<(ComboBox Picker, string Table, string ClassField)>();
        int groupRow = 0;
        foreach (var groupEntry in orderedGroups)
        {
            ObjectEditor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var group = groupEntry.Items;
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var conditionSlots = selectedClass.Name.Equals("Step", StringComparison.OrdinalIgnoreCase) &&
                (unifiedLanguage || groupEntry.Key.Equals("Conditions", StringComparison.OrdinalIgnoreCase))
                ? StepConditionLayout.GetSlots(group.Select(item => item.Field.Name), unifiedLanguage)
                : new Dictionary<string, int>();
            int index = conditionSlots.Count == 0 ? 0 : ((conditionSlots.Values.Max() / 2) + 1) * 2;
            foreach (var item in group)
            {
                int slot = conditionSlots.TryGetValue(item.Field.Name, out int pairedSlot) ? pairedSlot : index++;
                int row = slot / 2;
                int col = slot % 2;
                while (content.RowDefinitions.Count <= row) content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var field = item.Field;
                var rowPanel = new Grid { Margin = new Thickness(col == 0 ? 0 : 7, 0, col == 0 ? 7 : 0, 7) };
                rowPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.75, GridUnitType.Star) });
                rowPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

                var label = new TextBlock
                {
                    Text = field.Name,
                    FontSize = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = $"{field.Name} · тип: {field.DataType}"
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                Grid.SetColumn(label, 0);
                rowPanel.Children.Add(label);

                FrameworkElement editor;
                IReadOnlyList<LookupOption> options;
                try
                {
                    // Online reads the live related table. Offline first reads that same
                    // relation from the project snapshot, then falls back to its imported
                    // text-list copy. No SQL connection is used in Offline mode.
                    options = offline
                        ? GetOfflineLookupOptions(field, selectedClass.Name, selectedClass.PrimaryStorage?.TableName)
                        : lookups == null
                            ? Array.Empty<LookupOption>()
                             : await lookups.TryGetAsync(
                                selectedClass.Name,
                                selectedClass.PrimaryStorage?.TableName,
                                field.Name,
                                default,
                                field.Name.Equals("Type", StringComparison.OrdinalIgnoreCase) && selectedClass.Name.Equals("PLC", StringComparison.OrdinalIgnoreCase) ? "dbo.PLCType" : field.LookupTable,
                                field.Name.Equals("Type", StringComparison.OrdinalIgnoreCase) && selectedClass.Name.Equals("PLC", StringComparison.OrdinalIgnoreCase) ? "Record" : field.LookupKeyField,
                                field.Name.Equals("Type", StringComparison.OrdinalIgnoreCase) && selectedClass.Name.Equals("PLC", StringComparison.OrdinalIgnoreCase) ? "Name" : field.LookupDisplayField);
                }
                catch (Exception ex)
                {
                    options = Array.Empty<LookupOption>();
                    WriteTypeLookupDiagnostic($"EDITOR_OPTIONS_ERROR class={selectedClass?.Name} field={field.Name} offline={offline} error={ex}");
                }
                if (!IsCurrentRender()) return;
                if (field.Name.Contains("Type", StringComparison.OrdinalIgnoreCase))
                {
                    string currentValueForLog = GetText(field.Name);
                    WriteTypeLookupDiagnostic($"EDITOR_COMBO class={selectedClass?.Name} sourceTable={selectedClass?.PrimaryStorage?.TableName} offline={offline} currentKey='{currentValueForLog}' optionsCount={options.Count}");
                }
                bool knownLookupField = new[] { "Type", "PLC", "Area", "AreaName", "PLC_Class_Number", "PLCClassNumber", "PLCClasssNumber", "Class", "Unit" }
                    .Contains(field.Name, StringComparer.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(field.LookupTable) && !string.IsNullOrWhiteSpace(field.LookupKeyField));
                var comboOptions = options.ToList();
                string currentLookupValue = GetText(field.Name);
                bool isGeneratedArea = field.Name.Equals("Area", StringComparison.OrdinalIgnoreCase);
                bool isReadOnlyClassNumber = new[] { "PLC_Class_Number", "PLCClassNumber", "PLCClasssNumber" }.Contains(field.Name, StringComparer.OrdinalIgnoreCase);
                if (knownLookupField && !isReadOnlyClassNumber && !string.IsNullOrWhiteSpace(currentLookupValue)
                    && !options.Any(option => option.Key.Equals(currentLookupValue, StringComparison.OrdinalIgnoreCase)))
                {
                    var lookupName = field.Name.Equals("Type", StringComparison.OrdinalIgnoreCase) && selectedClass.Name.Equals("PLC", StringComparison.OrdinalIgnoreCase)
                        ? "PLC Type"
                        : string.IsNullOrWhiteSpace(field.LookupTable) ? $"для поля {field.Name}" : field.LookupTable;
                    AddLookupWarning(field.Name, options.Count == 0
                        ? $"{field.Name}={currentLookupValue}: список «{lookupName}» отсутствует, пуст или недоступен."
                        : $"{field.Name}={currentLookupValue}: значения нет в списке «{lookupName}».");
                }
                if (field.Name.Contains("Type", StringComparison.OrdinalIgnoreCase))
                    WriteTypeLookupDiagnostic($"COMBO_PREPARED class='{selectedClass?.Name}' currentKey='{currentLookupValue}' sourceOptions={options.Count} finalOptionsBeforeCurrent={comboOptions.Count}");
                // Area is generated/derived by the database. Show its current value as
                // read-only text; do not offer a lookup combo that could attempt an invalid write.
                // For other lookups, only add a fallback when the key is genuinely absent.
                if (!isGeneratedArea && comboOptions.Count > 0 && !comboOptions.Any(o => o.Key.Equals(currentLookupValue, StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(currentLookupValue))
                    comboOptions.Add(new LookupOption { Key = currentLookupValue, Display = $"{currentLookupValue} · текущее значение" });
                if (!isGeneratedArea && comboOptions.Count == 0 && knownLookupField && !string.IsNullOrWhiteSpace(currentLookupValue))
                    comboOptions.Add(new LookupOption { Key = currentLookupValue, Display = currentLookupValue });
                var signalField = signalFields.FirstOrDefault(signal =>
                    field.Name.Equals(signal.Field, StringComparison.OrdinalIgnoreCase));
                if (signalField.Table != null)
                {
                    var picker = new ComboBox { Tag = field.Name, Height = 30, IsEnabled = false,
                        DisplayMemberPath = nameof(LookupOption.Display), SelectedValuePath = nameof(LookupOption.Key) };
                    signalPickers.Add((picker, signalField.Table, signalField.ClassField));
                    editor = picker;
                }
                else if (isGeneratedArea || isReadOnlyClassNumber)
                {
                    string readOnlyValue = currentLookupValue;
                    if (isGeneratedArea)
                    {
                        var areaOption = options.FirstOrDefault(o => o.Key.Equals(currentLookupValue, StringComparison.OrdinalIgnoreCase));
                        if (areaOption != null && !string.IsNullOrWhiteSpace(areaOption.Display) && !areaOption.Display.Equals(currentLookupValue, StringComparison.OrdinalIgnoreCase))
                            readOnlyValue = AreaDisplayFormatter.Format(currentLookupValue, AreaDisplayFormatter.ExtractName(currentLookupValue, areaOption.Display));
                    }
                    var readOnlyArea = new TextBox
                    {
                        Text = readOnlyValue,
                        Height = 30,
                        Padding = new Thickness(7, 3, 7, 3),
                        IsReadOnly = true,
                        IsTabStop = false,
                        Tag = field.Name,
                        ToolTip = isGeneratedArea
                            ? "Area формируется автоматически. Изменение отключено, чтобы избежать ошибки записи."
                            : "PLC_Class_Number задаётся конфигурацией и доступен только для чтения."
                    };
                    readOnlyArea.SetResourceReference(Control.BackgroundProperty, "BrushPanel");
                    readOnlyArea.SetResourceReference(Control.ForegroundProperty, "BrushTextSecondary");
                    readOnlyArea.SetResourceReference(Control.BorderBrushProperty, "BrushBorder");
                    editor = readOnlyArea;
                }
                else if (!MsTypeCatalog.IsField(field.Name) && (field.Name.Equals("Type", StringComparison.OrdinalIgnoreCase)
                    ? CanUseTypeLookup(options, currentLookupValue)
                    : options.Count > 0 || knownLookupField))
                {
                    var combo = new ComboBox
                    {
                        Height = 30,
                        Padding = new Thickness(6, 2, 6, 2),
                        Tag = field.Name,
                        ItemsSource = comboOptions,
                        DisplayMemberPath = nameof(LookupOption.Display),
                        SelectedValuePath = nameof(LookupOption.Key),
                        SelectedValue = currentLookupValue,
                        ToolTip = options.Count > 0
                            ? $"{field.Name}: значения из локального/связанного справочника ({options.Count} знач.)"
                            : $"{field.Name}: в снимке нет копии справочника; доступно текущее значение"
                    };
                    combo.SetResourceReference(Control.BackgroundProperty, "BrushPanel");
                    combo.SetResourceReference(Control.ForegroundProperty, "BrushText");
                    combo.SetResourceReference(Control.BorderBrushProperty, "BrushBorder");
                    if (field.Name.Contains("Type", StringComparison.OrdinalIgnoreCase)
                        || !string.IsNullOrWhiteSpace(field.LookupTable)
                        || !string.IsNullOrWhiteSpace(field.LookupKeyField))
                    {
                        combo.SelectionChanged += (_, _) =>
                        {
                            if (IsCurrentRender()) UpdateObjectTypePreviewFromEditors();
                        };
                    }
                    editor = combo;
                }
                else
                {
                    var box = new TextBox
                    {
                        Text = GetText(field.Name),
                        Height = 30,
                        Padding = new Thickness(7, 3, 7, 3),
                        Tag = field.Name,
                        TextWrapping = TextWrapping.NoWrap,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        ToolTip = $"{field.Name} · тип: {field.DataType}"
                    };
                    box.SetResourceReference(Control.BackgroundProperty, "BrushPanel");
                    box.SetResourceReference(Control.ForegroundProperty, "BrushText");
                    box.SetResourceReference(Control.BorderBrushProperty, "BrushBorder");
                    editor = CreateCardFieldEditor(selectedRow.Table.Columns[field.Name], box, field.DataType);
                    if (field.Name.Equals("MS_NO", StringComparison.OrdinalIgnoreCase)
                        || field.Name.Equals("DescriptionL1", StringComparison.OrdinalIgnoreCase)
                        || field.Name.Equals("DescriptionL2", StringComparison.OrdinalIgnoreCase))
                        box.TextChanged += (_, _) =>
                        {
                            if (IsCurrentRender()) UpdateObjectTypePreviewFromEditors();
                        };
                }
                if (editor is TextBox addressInput && PlcAddressCatalog.IsSuggestedField(field.Name)
                    && selectedClass.PrimaryStorage is { } storage)
                {
                    string SelectedPlc() => FindEditorControls(ObjectEditor).OfType<ComboBox>()
                        .FirstOrDefault(c => string.Equals(c.Tag as string, "PLC", StringComparison.OrdinalIgnoreCase))
                        ?.SelectedValue?.ToString() ?? GetText("PLC");
                    editor = InputPlaceholder.WithAddressList(addressInput, addressInput, async () =>
                    {
                        if (!IsCurrentRender()) return null;
                        var plc = SelectedPlc();
                        var choices = await PlcAddressCatalog.SuggestAddressesAsync(RequireWorkspace(), storage.TableName,
                            plc, selectedClass.ClassNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), default);
                        return IsCurrentRender() && plc == SelectedPlc() ? choices.GetValueOrDefault(field.Name) : null;
                    });
                }
                if (editor is TextBox typeBox
                    && (field.Name.Contains("Type", StringComparison.OrdinalIgnoreCase)
                        || !string.IsNullOrWhiteSpace(field.LookupTable)
                        || !string.IsNullOrWhiteSpace(field.LookupKeyField)))
                {
                    typeBox.TextChanged += (_, _) =>
                    {
                        if (IsCurrentRender()) UpdateObjectTypePreviewFromEditors();
                    };
                }
                if (editor is TextBox msTypeInput && MsTypeCatalog.IsField(field.Name) && selectedClass.PrimaryStorage is { } msStorage)
                {
                    var previewImages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    editor = InputPlaceholder.WithAddressList(msTypeInput, msTypeInput, async () =>
                    {
                        if (!IsCurrentRender()) return null;
                        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        var values = await MsTypeCatalog.ReadAsync(RequireWorkspace(), msStorage.TableName,
                            selectedClass.ClassNumber.ToString(), (type, row) =>
                            {
                                var description = ProjectClassCatalog.Read(row, "DescriptionL1") + " "
                                    + ProjectClassCatalog.Read(row, "DescriptionL2");
                                var image = GetMsTypePreviewImage(msStorage.TableName, type,
                                    ProjectClassCatalog.Read(row, "MS_NO"), description, allowGenericValve: false);
                                if (!images.TryAdd(type, image) && images[type] != image)
                                    images[type] = null;
                            });
                        if (!IsCurrentRender()) return null;
                        previewImages = images;
                        return values;
                    }, true, option => CreateMsTypeMenuHeader(msStorage.TableName, option, previewImages.GetValueOrDefault(option.Key)),
                        initialMsTypeName: MsTypeCatalog.ReadName(GetText));
                }
                if (editor is TextBox plain)
                {
                    string hint = InputPlaceholder.EmptyHint(new ColumnInfo { DataType = field.DataType ?? "" });
                    editor = InputPlaceholder.Wrap(plain, new TextBlock { Text = hint });
                    editor.HorizontalAlignment = HorizontalAlignment.Stretch;
                }
                else if (editor is ComboBox picker) editor = InputPlaceholder.Lookup(picker);
                Grid.SetColumn(editor, 1);
                rowPanel.Children.Add(editor);
                Grid.SetColumn(rowPanel, col);
                Grid.SetRow(rowPanel, row);
                content.Children.Add(rowPanel);
            }

            var card = CreateObjectGroupCard(groupEntry.Key, group.Count, content);
            Grid.SetRow(card, groupRow++);
            ObjectEditor.Children.Add(card);
        }

        if (!IsCurrentRender()) return;
        foreach (var (picker, table, classField) in signalPickers)
        {
            var field = (string)picker.Tag;
            var controls = FindEditorControls(ObjectEditor).ToList();
            FrameworkElement Find(string name) => name == null ? null : controls.FirstOrDefault(c => string.Equals(c.Tag as string, name, StringComparison.OrdinalIgnoreCase));
            string Value(string name) => Find(name) switch
            {
                TextBox text => text.Text.Trim(),
                ComboBox combo => Convert.ToString(combo.SelectedValue) ?? "",
                _ => GetText(name)
            };
            int revision = 0;
            async Task Refresh()
            {
                int request = ++revision;
                bool Current() => IsCurrentRender() && request == revision;
                string plc = Value("PLC");
                string number = classField == null ? null : Value(classField);
                bool original = plc == GetText("PLC") && (classField == null || number == GetText(classField));
                string previous = Convert.ToString(picker.SelectedValue);
                picker.IsEnabled = false;
                picker.ItemsSource = null;
                try
                {
                    var options = new List<LookupOption>();
                    int classId = 0;
                    if (int.TryParse(plc, out int plcId) && (classField == null || int.TryParse(number, out classId)))
                    {
                        var filters = new Dictionary<string, object> { ["PLC"] = plcId };
                        if (classField != null) filters["PLC_Class_Number"] = classId;
                        var rows = await ReadProjectRowsAsync(RequireWorkspace(), table, filters, Current);
                        if (!Current()) return;
                        foreach (var signal in rows)
                        {
                            var key = ProjectClassCatalog.Read(signal, "Record");
                            if (key == null) continue;
                            var name = ProjectClassCatalog.Read(signal, "Name") ?? ProjectClassCatalog.Read(signal, "Name_L1")
                                ?? ProjectClassCatalog.Read(signal, "NameL1") ?? ProjectClassCatalog.Read(signal, "Tag");
                            options.Add(new LookupOption { Key = key, Display = LookupOptionDisplayFormatter.FormatLabel(key, name) });
                        }
                    }
                    if (!Current()) return;
                    var choices = LookupOptionRules.KeepUnambiguousKeys(options).ToList();
                    if (classField == null && selectedRow.Table.Columns[field].AllowDBNull)
                        choices.Insert(0, new LookupOption { Key = "", Display = "(не задано)" });
                    string selected = original ? GetText(field) : classField == null ? null : previous;
                    if (original && !string.IsNullOrEmpty(selected) && !choices.Any(o => o.Key == selected))
                        choices.Add(new LookupOption { Key = selected, Display = $"{selected} · текущая ссылка не найдена" });
                    picker.ItemsSource = choices;
                    picker.SelectedValue = selected;
                    picker.IsEnabled = true;
                }
                catch (Exception ex)
                {
                    if (Current()) ShowActionFeedback($"{field}: {Infrastructure.UserErrorMessage.Format(ex)}", isError: true);
                }
            }
            foreach (var dependency in new[] { Find("PLC"), Find(classField) })
            {
                if (dependency is TextBox text) text.TextChanged += async (_, _) => await Refresh();
                if (dependency is ComboBox combo) combo.SelectionChanged += async (_, _) => await Refresh();
            }
            await Refresh();
            if (!IsCurrentRender()) return;
        }
        UpdateObjectTypePreviewFromEditors();
        if (SelectedOverviewItem != null)
        {
            _renderedOverviewRow = selectedRow;
            ApplyAuthorizationUi();
        }
        _status = $"{(offline ? "Offline · " : string.Empty)}{selectedClass.Name} · показаны все {actualFields.Count} полей · {(offline ? "значения взяты из локального снимка" : "связанные поля — выпадающие списки")}";
    }

    private static (string Field, string Table, string ClassField)[] GetSignalLookupFields(string table) =>
        table?.ToUpperInvariant() switch
        {
            "DBO.REGLERS" => [("AI_Number", "dbo.AnaIN", "AI_Number_Class"), ("AO_Number", "dbo.AnaOUT", "AO_Number_Class")],
            "DBO.STATUSES" => [("LSL_Sensor", "dbo.DiscretIN", null), ("LSH_Sensor", "dbo.DiscretIN", null)],
            _ => []
        };

    private static bool CanUseTypeLookup(IReadOnlyList<LookupOption> options, string currentValue) =>
        options.Count > 0 && (string.IsNullOrWhiteSpace(currentValue) ||
            options.Any(option => string.Equals(option.Key, currentValue, StringComparison.OrdinalIgnoreCase)));

    private static void AddLookupWarning(string fieldName, string message)
        => SessionTestLog.Trace("СПРАВОЧНИКИ-РЕЖИМ3", $"{fieldName}: {message}");


    private static Border CreateObjectGroupCard(string group, int fieldCount, Grid content)
    {
        var heading = new TextBlock
        {
            Text = $"{group} · {fieldCount} полей",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 9)
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "BrushText");
        var section = new StackPanel();
        section.Children.Add(heading);
        section.Children.Add(content);

        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 9),
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = section
        };
        card.SetResourceReference(Border.BackgroundProperty, "BrushBase");
        card.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
        return card;
    }

    private static string ResolveDisplayGroupForObject(string className, string fieldName, string configuredGroup)
    {
        if (className.Equals("Step", StringComparison.OrdinalIgnoreCase) &&
            fieldName.Equals("Type", StringComparison.OrdinalIgnoreCase))
            return "Type";

        string inferred = Core.Architecture.FieldGroupCatalog.Resolve(className, fieldName);
        string configured = configuredGroup?.Trim();

        // Legacy schema readers often mark every SQL column as Config. Prefer the
        // engineering catalog for fields that have a known Object/Visual role.
        if (string.IsNullOrWhiteSpace(configured) ||
            (configured.Equals("Config", StringComparison.OrdinalIgnoreCase) &&
             !inferred.Equals("Config", StringComparison.OrdinalIgnoreCase)))
            return inferred;

        return configured;
    }

    private static int ObjectGroupOrder(string group, bool isStep = false) => group.ToUpperInvariant() switch
    {
        "OBJECT" => 0, "VISUAL" => 1, "TYPE" when isStep => 1, "CONFIG" => 2,
        "CONDITIONS" => 3, "PARAMETERS" => 4, "ПРОЧЕЕ" => 100, _ => 50
    };

    private IReadOnlyList<LookupOption> GetOfflineLookupOptions(Core.Architecture.FieldDefinition field, string className, string sourceTable)
        => OfflineLookupOptionsService.Get(_offlineProject, className, sourceTable, field);

    private static readonly object _typeLookupLogLock = new();

    private static void WriteTypeLookupDiagnostic(string message)
    {
        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Configurator", "Logs");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "TypeLookup.log");
            lock (_typeLookupLogLock)
            {
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}", new UTF8Encoding(false));
            }
        }
        catch
        {
            // Diagnostics must never break object editing.
        }
    }

    private static string GetRecordValue(Core.Projects.ProjectRecord record, string propertyName)
    {
        if (record?.Values == null || string.IsNullOrWhiteSpace(propertyName)) return string.Empty;
        foreach (var pair in record.Values)
            if (pair.Key.Equals(propertyName, StringComparison.OrdinalIgnoreCase)) return pair.Value?.ToString()?.Trim('"') ?? string.Empty;
        return string.Empty;
    }

    private async Task SaveObjectWithLookupControlsAsync()
    {
        var row = _selectedRow;
        var cls = ObjectCardClass;
        var overview = SelectedOverviewItem;
        if (row == null || cls?.PrimaryStorage == null) return;
        bool offline = _offlineProject != null;
        var table = cls.PrimaryStorage.TableName;
        try
        {
            foreach (var (field, _, classField) in GetSignalLookupFields(table))
            {
                if (!row.Table.Columns.Contains(field)) continue;
                var picker = FindEditorControls(ObjectEditor).OfType<ComboBox>().FirstOrDefault(c => string.Equals(c.Tag as string, field, StringComparison.OrdinalIgnoreCase));
                if (picker == null || !picker.IsEnabled || (picker.SelectedValue == null && !string.IsNullOrWhiteSpace(GetText(field))))
                    throw new InvalidOperationException(classField == null
                        ? $"Проверьте PLC и выбор DI для {field}."
                        : $"Проверьте PLC, класс и выбор сигнала для {field}.");
            }

            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var control in FindEditorControls(ObjectEditor))
            {
                if (control.Tag is not string field || !row.Table.Columns.Contains(field)) continue;
                if (overview != null && control is TextBox { IsReadOnly: true }) continue;
                string text = control switch { TextBox box => box.Text, ComboBox combo => Convert.ToString(combo.SelectedValue) ?? "", _ => null };
                if (!offline && control is ComboBox lookupCombo)
                {
                    var definition = cls.Fields.FirstOrDefault(f => f.Name.Equals(field, StringComparison.OrdinalIgnoreCase));
                    if (lookupCombo.Items.Count == 0 && definition != null && !definition.Nullable)
                        throw new InvalidOperationException($"Поле «{field}» связано со справочником, но список значений пуст. Сохранение заблокировано.");
                    if (!string.IsNullOrWhiteSpace(text) && !lookupCombo.Items.Cast<object>().OfType<LookupOption>().Any(o => o.Key.Equals(text, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException($"Поле «{field}»: выберите существующее значение из справочника.");
                }
                if (overview != null && string.Equals(text, GetText(field), StringComparison.Ordinal)) continue;
                if (overview?.OverviewSchema.Columns.FirstOrDefault(column => column.Name.Equals(field, StringComparison.OrdinalIgnoreCase))
                    is { } schemaColumn && (schemaColumn.IsReadOnly || schemaColumn.IsComputed || schemaColumn.IsIdentity)) continue;
                values[field] = ConvertEditorValue(field, text);
            }
            if (overview != null && values.Count == 0) return;

            var identity = overview?.OverviewIdentity ?? await BuildIdentityAsync();
            if (!ReferenceEquals(row, _selectedRow) || !ReferenceEquals(cls, ObjectCardClass)) return;
            var keyColumns = identity.Keys.ToList();
            if (keyColumns.Count == 0) throw new InvalidOperationException("Не удалось определить ключ изменяемой записи.");
            await UpdateAndJournalAsync(table, keyColumns, identity, values, row, $"Изменён объект «{PickName(row, cls)}»");
            bool orderChanged = values.Any(pair => (ObjectNameColumns.Contains(pair.Key, StringComparer.OrdinalIgnoreCase) ||
                pair.Key.Equals("Record", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("PLC", StringComparison.OrdinalIgnoreCase)) &&
                !Equals(row[pair.Key], pair.Value ?? DBNull.Value));
            foreach (var pair in values)
                row[pair.Key] = pair.Value ?? DBNull.Value;
            if (ReferenceEquals(row, _selectedRow))
            {
                if (overview != null) UpdateOverviewAfterSave(overview, row, values);
                else if (orderChanged)
                {
                    var rowIndex = _objects.Rows.IndexOf(row);
                    RefreshObjectListAfterSave(item => item.RowIndex == rowIndex);
                }
                BuildObjectEditor();
            }
            _status = offline ? "Объект сохранён в локальном проекте" : "Объект сохранён · связанные поля проверены по справочникам";
            ShowActionFeedback($"Изменения объекта «{PickName(row, cls)}» сохранены");
        }
        catch (Exception ex)
        {
            ShowActionFeedback($"Ошибка: {Configurator.Infrastructure.UserErrorMessage.Format(ex)}", isError: true);
            Configurator.Infrastructure.ModernDialog.Show(Configurator.Infrastructure.UserErrorMessage.Format(ex), "Сохранение объекта", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    private object ConvertEditorValue(string field, string text)
    {
        var column = _selectedRow?.Table.Columns[field];
        if (column == null) return text ?? "";
        if (string.IsNullOrWhiteSpace(text)) return DBNull.Value;
        var type = Nullable.GetUnderlyingType(column.DataType) ?? column.DataType;
        try
        {
            if (type == typeof(string)) return text;
            if (type == typeof(int)) return int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(long)) return long.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(short)) return short.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(byte)) return byte.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(decimal)) return decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(double)) return double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(float)) return float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (type == typeof(bool)) return text switch { "1" => true, "0" => false, _ => bool.Parse(text) };
            if (type == typeof(Guid)) return Guid.Parse(text);
            return Convert.ChangeType(text, type, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch { throw new InvalidOperationException($"Поле «{field}» требует значение типа {type.Name}, но «{text}» нельзя преобразовать."); }
    }

    internal static FrameworkElement CreateCardFieldEditor(DataColumn column, TextBox input, string declaredType = null)
    {
        var info = new ColumnInfo { Name = column.ColumnName, DataType = column.DataType.Name };
        if (!column.ColumnName.Equals("MS_NO", StringComparison.OrdinalIgnoreCase) && !InputPlaceholder.IsFlag(info))
        {
            info.DataType = declaredType ?? "";
            if (!InputPlaceholder.IsFlag(info)) return input;
        }

        var field = InputPlaceholder.Flag(info, input);
        field.IsEnabled = !input.IsReadOnly && input.IsEnabled;
        field.Tag = input;
        return field;
    }

    internal static IEnumerable<FrameworkElement> FindEditorControls(DependencyObject root)
    {
        if (root == null) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Border { Tag: TextBox flagValue }) yield return flagValue;
            if (child is TextBox || child is ComboBox) yield return (FrameworkElement)child;
            foreach (var nested in FindEditorControls(child)) yield return nested;
        }
    }
    private sealed record LookupFieldItem(Core.Architecture.FieldDefinition Field, string Group);
}
