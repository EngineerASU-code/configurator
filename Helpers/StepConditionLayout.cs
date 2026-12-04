using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Configurator;

internal static class StepConditionLayout
{
    internal static Dictionary<string, int> GetEditorSlots(string tableName, IEnumerable<ColumnInfo> columns, string className = null)
    {
        string table = tableName?.Split('.').Last().Trim().Trim('[', ']').ToUpperInvariant();
        bool isStep = className == null
            ? table is "STEP" or "PROG_STEP" or "PROGRAMSTEP"
            : className.Equals("Step", StringComparison.OrdinalIgnoreCase);
        return isStep && MainWindow.IsUnifiedLanguageEnabled
            ? GetSlots(columns.Where(column => !column.IsReadOnly).Select(column => column.Name), unifiedLanguage: true)
            : new Dictionary<string, int>();
    }

    internal static Dictionary<string, int> GetSlots(IEnumerable<string> fieldNames, bool unifiedLanguage)
    {
        var rows = fieldNames.Select(name => (Name: name, Match: Regex.Match(name,
                @"^Condition_([0-9]{2})_(Name|Description)_?L([12])$", RegexOptions.IgnoreCase)))
            .Where(field => field.Match.Success)
            .Select(field => (field.Name,
                Number: field.Match.Groups[1].Value,
                IsDescription: field.Match.Groups[2].Value.Equals("Description", StringComparison.OrdinalIgnoreCase),
                IsSecondLanguage: field.Match.Groups[3].Value == "2"))
            .GroupBy(field => (field.Number, IsDescription: !unifiedLanguage && field.IsDescription))
            .OrderBy(row => row.Key.IsDescription)
            .ThenBy(row => row.Key.Number, StringComparer.Ordinal);

        var slots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int rowIndex = 0;
        foreach (var row in rows)
        {
            foreach (var column in row.GroupBy(field => unifiedLanguage ? field.IsDescription : field.IsSecondLanguage))
                slots.Add(column.First().Name, rowIndex * 2 + (column.Key ? 1 : 0));
            rowIndex++;
        }
        return slots;
    }

    internal static void AddEditorPairs(Panel panel, Dictionary<int, FrameworkElement> editors)
    {
        foreach (var row in editors.OrderBy(field => field.Key).GroupBy(field => field.Key / 2))
        {
            if (row.Count() == 1)
            {
                panel.Children.Add(row.First().Value);
                continue;
            }

            var pair = new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var field in row)
            {
                Grid.SetColumn(field.Value, field.Key % 2);
                pair.Children.Add(field.Value);
            }
            panel.Children.Add(pair);
        }
    }
}
