using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Configurator;

public partial class ProjectModeView
{
    private static readonly Dictionary<string, BitmapImage> ObjectPreviewImages = new(StringComparer.OrdinalIgnoreCase);

    private static string GetMsTypePreviewImage(string tableName, string msType, string msNo, string description = null,
        bool allowGenericValve = true)
    {
        var type = msType?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(type) || type == "0") return null;

        var table = tableName?.ToUpperInvariant();
        var position = ValveNormalPosition(msNo).ToLowerInvariant();
        var name = (description ?? "").Replace('_', ' ').ToLowerInvariant();
        switch (table)
        {
            case "DBO.VALVE":
            case "DBO.VALVES":
                if (name.Contains("бабочка"))
                {
                    if (name.Contains("межфланцев")) return "butterfly-wafer.jpg";
                    if (name.Contains("резьба сварка")) return "butterfly-thread-weld.jpg";
                    if (name.Contains("резьба резьба")) return "butterfly-thread.jpg";
                    if (name.Contains("сварка сварка")) return "butterfly-weld.jpg";
                    return allowGenericValve ? "Valves.jpg" : null;
                }

                if (name.Contains("шаровый")) return "schematic-ball-valve.png";
                if (name.Contains("постоянного давления")) return "schematic-pressure-valve.png";
                if (name.Contains("регулирующ")) return "schematic-control-valve.png";
                if (name.Contains("односедельный") && !name.Contains("протеч"))
                {
                    if (name.Contains("корпус k") && position.Length > 0) return $"seat-k-{position}.jpg";
                    if (name.Contains("корпус p") && position.Length > 0) return $"seat-p-{position}.jpg";
                    if (name.Contains("корпус l")) return position == "nc" ? "seat-l-nc.jpg" : "schematic-seat-l.png";
                    if (name.Contains("корпус t")) return "schematic-seat-t.png";
                }

                return type switch
                {
                    "CP" => "schematic-pressure-valve.png",
                    "SK" when position.Length > 0 => $"seat-k-{position}.jpg",
                    "ST" => "schematic-seat-t.png",
                    _ => allowGenericValve ? "Valves.jpg" : null
                };

            case "DBO.VALVE2S":
            case "DBO.VALVES2S":
                if (type == "DEC" && position == "nc" && name.Contains("корпус e"))
                    return name.Contains("протеч") ? "mixproof-e-leak.jpg" : "mixproof-e.jpg";
                return allowGenericValve ? "Valves2S.jpg" : null;

            case "DBO.MOTORS":
                return type switch
                {
                    "BAC" => "schematic-screw-pump.png",
                    "M" => "schematic-crusher.png",
                    "MIX" => "schematic-mixer.png",
                    _ => "schematic-motor.png"
                };

            case "DBO.ANAOUT":
                return type switch
                {
                    "RV" => "schematic-control-valve.png",
                    "SC" => "schematic-vfd.png",
                    _ => "schematic-instrument.png"
                };

            case "DBO.ANAIN":
            case "DBO.DISCRETIN":
                return "schematic-instrument.png";

            default:
                return null;
        }
    }

    private string GetMsTypeDescription() => GetPreviewField("DescriptionL1") + " " + GetPreviewField("DescriptionL2");

    private static string ValveNormalPosition(string msNo) => msNo?.Trim().ToUpperInvariant() switch
    {
        "1" or "TRUE" or "NO" => "NO",
        "0" or "FALSE" or "NC" => "NC",
        _ => ""
    };

    private string GetPreviewField(string fieldName)
    {
        var editor = FindEditorControls(ObjectEditor).FirstOrDefault(control =>
            string.Equals(control.Tag as string, fieldName, StringComparison.OrdinalIgnoreCase));
        return editor switch
        {
            TextBox text => text.Text,
            ComboBox combo => Convert.ToString(combo.SelectedValue),
            _ => GetText(fieldName)
        };
    }

    private FrameworkElement CreateMsTypeMenuHeader(string tableName, LookupOption option, string recordedImage)
    {
        string msType = option.Key;
        bool isCurrent = string.Equals(msType.Trim(), GetPreviewField("MS_Type")?.Trim(), StringComparison.OrdinalIgnoreCase);
        var msNo = isCurrent ? GetPreviewField("MS_NO") : null;
        var imageName = isCurrent
            ? GetMsTypePreviewImage(tableName, msType, msNo, GetMsTypeDescription(), allowGenericValve: false)
            : recordedImage;
        if (imageName == null) return null;

        var position = ValveNormalPosition(msNo);
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new Image
        {
            Source = LoadObjectPreviewImage(imageName),
            Width = 24,
            Height = 24,
            Margin = new Thickness(0, 0, 8, 0)
        });
        header.Children.Add(new TextBlock
        {
            Text = position.Length == 0 ? option.Display : $"{option.Display} · {position}",
            VerticalAlignment = VerticalAlignment.Center
        });
        return header;
    }

    private void UpdateObjectTypePreviewFromEditors()
    {
        var selectedClass = ObjectCardClass;
        if (selectedClass == null || _selectedRow == null) return;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_selectedRow.Table.Columns.Contains("Type"))
            values["Type"] = GetText("Type");

        foreach (var control in FindEditorControls(ObjectEditor))
        {
            if (control.Tag is not string fieldName) continue;
            var definition = selectedClass.Fields.FirstOrDefault(field => field.Name.Equals(fieldName, StringComparison.OrdinalIgnoreCase));
            bool isTypeOrLookupField = fieldName.Contains("Type", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(definition?.LookupTable)
                || !string.IsNullOrWhiteSpace(definition?.LookupKeyField);
            if (!isTypeOrLookupField || IsScopeField(fieldName)
                || fieldName.Equals("PLC_Class_Number", StringComparison.OrdinalIgnoreCase)
                || fieldName.Equals("PLCClassNumber", StringComparison.OrdinalIgnoreCase)
                || fieldName.Equals("PLCClasssNumber", StringComparison.OrdinalIgnoreCase))
                continue;

            if (control is ComboBox combo)
            {
                var selectedKey = Convert.ToString(combo.SelectedValue) ?? string.Empty;
                var selectedOption = combo.SelectedItem as LookupOption
                    ?? combo.Items.OfType<LookupOption>().FirstOrDefault(option => option.Key.Equals(selectedKey, StringComparison.OrdinalIgnoreCase));
                values[fieldName] = selectedOption?.Display ?? selectedKey;
            }
            else if (control is TextBox textBox)
            {
                if (!string.IsNullOrWhiteSpace(textBox.Text)) values[fieldName] = textBox.Text;
            }
        }

        ApplyObjectTypePreview(selectedClass.Name, values, selectedClass.PrimaryStorage?.TableName,
            GetPreviewField("MS_Type"), GetPreviewField("MS_NO"), GetMsTypeDescription());
    }

    private void UpdateConfigurationTypePreview(DataRow row)
    {
        if (row == null || !ReferenceEquals(_selectedRow, row)) return;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (row.Table.Columns.Contains("Type"))
        {
            var typeEditor = FindEditorControls(ObjectEditor)
                .FirstOrDefault(control => control.Tag is string fieldName
                    && fieldName.Equals("Type", StringComparison.OrdinalIgnoreCase));

            if (typeEditor is ComboBox combo)
            {
                var option = combo.SelectedItem as LookupOption;
                var display = option?.Display?.Trim();
                if (!string.IsNullOrWhiteSpace(display)
                    && !display.Equals("(не задано)", StringComparison.OrdinalIgnoreCase))
                    values["Type"] = display;
                else if (!string.IsNullOrWhiteSpace(combo.SelectedValue?.ToString()))
                    values["Type"] = combo.SelectedValue.ToString();
            }
            else if (typeEditor is TextBox textBox)
            {
                values["Type"] = textBox.Text;
            }

            if (!values.ContainsKey("Type") && !row.IsNull("Type"))
                values["Type"] = Convert.ToString(row["Type"]) ?? string.Empty;
        }

        ApplyObjectTypePreview("PLC", values);
    }

    private void ApplyObjectTypePreview(string className, IReadOnlyDictionary<string, string> values,
        string tableName = null, string msType = null, string msNo = null, string description = null)
    {
        string typeImage = GetMsTypePreviewImage(tableName, msType, msNo, description);
        string imageName = typeImage ?? ResolveObjectPreviewImage(className, values);
        TxtValvePreviewType.Text = "";
        if (imageName != null)
        {
            try
            {
                ImgObjectTypePreview.Source = LoadObjectPreviewImage(imageName);
                ImgObjectTypePreview.Visibility = Visibility.Visible;
                TxtPreviewGlyph.Visibility = Visibility.Collapsed;
                if (typeImage != null)
                {
                    var position = ValveNormalPosition(msNo);
                    TxtValvePreviewType.Text = position.Length == 0 ? msType : $"{msType} · {position}";
                }
                return;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ObjectPreview] {imageName}: {ex.Message}");
            }
        }

        ImgObjectTypePreview.Source = null;
        ImgObjectTypePreview.Visibility = Visibility.Collapsed;
        TxtPreviewGlyph.Visibility = Visibility.Visible;
        TxtPreviewGlyph.Text = className?.Length > 3 ? className[..3].ToUpperInvariant() : className?.ToUpperInvariant() ?? "OBJ";
    }

    private static string ResolveObjectPreviewImage(string className, IReadOnlyDictionary<string, string> values) =>
        Core.Architecture.ObjectTypePreviewCatalog.Resolve(className, values);

    private static bool IsScopeField(string name) =>
        name.Equals("PLC", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Area", StringComparison.OrdinalIgnoreCase)
        || name.Equals("AreaName", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Record", StringComparison.OrdinalIgnoreCase);

    private static BitmapImage LoadObjectPreviewImage(string imageName)
    {
        if (ObjectPreviewImages.TryGetValue(imageName, out var cached)) return cached;

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://application:,,,/Images/ObjectPreviews/{imageName}", UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        ObjectPreviewImages[imageName] = image;
        return image;
    }
}
