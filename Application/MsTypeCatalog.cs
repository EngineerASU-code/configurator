using Configurator.Core.Projects;

namespace Configurator;

internal static class MsTypeCatalog
{
    internal static bool IsField(string name) => string.Equals(name, "MS_Type", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<string> DescriptionColumns { get; } =
        ["DescriptionL1", "Description_L1", "DescriptionL2", "Description_L2"];

    internal static string ReadName(Func<string, string> read) =>
        DescriptionColumns.Select(read).Select(CleanName).FirstOrDefault(name => name.Length > 0) ?? "";

    private static string CleanName(string name) => name?.Replace('_', ' ').Trim() ?? "";

    internal static string Format(string code, string name) =>
        string.IsNullOrWhiteSpace(code) || code.Trim() == "0" ? code
            : LookupOptionDisplayFormatter.FormatLabel(code, CleanName(name));

    internal static async Task<List<LookupOption>> ReadAsync(IProjectWorkspace workspace, string table, string classNumber,
        Action<string, ProjectRecord> observe = null)
    {
        var namesByCode = new SortedDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var schema = (await workspace.GetTablesAsync(default).ConfigureAwait(false))
            .First(t => t.TableName.Equals(table, StringComparison.OrdinalIgnoreCase));
        var classColumn = ProjectClassCatalog.FindClassColumn(schema.Columns.Select(c => c.Name));
        if (classColumn != null && string.IsNullOrWhiteSpace(classNumber)) return new();
        for (int number = 1; ; number++)
        {
            var page = await workspace.ReadPageAsync(new ProjectReadQuery { TableName = table, PageNumber = number, PageSize = 1000 }, default).ConfigureAwait(false);
            foreach (var row in page.Items)
                if ((classColumn == null || ProjectClassCatalog.Read(row, classColumn) == classNumber)
                    && ProjectClassCatalog.Read(row, "MS_Type") is string value)
                {
                    if (!namesByCode.TryGetValue(value, out var names))
                        namesByCode[value] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string name = ReadName(column => ProjectClassCatalog.Read(row, column));
                    if (name.Length > 0) names.Add(name);
                    observe?.Invoke(value, row);
                }
            if (number >= page.TotalPages || page.Items.Count == 0) break;
        }
        return namesByCode.Select(entry => new LookupOption
        {
            Key = entry.Key,
            Display = Format(entry.Key, entry.Value.Count == 1 ? entry.Value.First() : null)
        }).ToList();
    }
}
