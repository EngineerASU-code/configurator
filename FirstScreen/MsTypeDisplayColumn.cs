using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Configurator;

internal sealed class MsTypeDisplayColumn : DataGridTextColumn
{
    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
    {
        var element = base.GenerateElement(cell, dataItem);
        if (element is not TextBlock text || dataItem is not DataRowView row) return element;

        var binding = new MultiBinding { Mode = BindingMode.OneWay, Converter = CaptionConverter.Instance };
        binding.Bindings.Add(new Binding($"[{SortMemberPath}]"));
        foreach (string column in MsTypeCatalog.DescriptionColumns.Where(row.Row.Table.Columns.Contains))
            binding.Bindings.Add(new Binding($"[{column}]"));
        BindingOperations.SetBinding(text, TextBlock.TextProperty, binding);
        return text;
    }

    private sealed class CaptionConverter : IMultiValueConverter
    {
        internal static readonly CaptionConverter Instance = new();

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            string code = Read(values[0]);
            string name = values.Skip(1).Select(Read).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value.Trim('_', ' ')));
            return MsTypeCatalog.Format(code, name);
        }

        private static string Read(object value) =>
            value == DependencyProperty.UnsetValue ? "" : System.Convert.ToString(value) ?? "";

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
