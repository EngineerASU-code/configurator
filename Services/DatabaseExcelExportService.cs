using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using static Configurator.SpreadsheetXml;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Architecture;
using Configurator.Core.Projects;
using Microsoft.Data.SqlClient;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator;

public static class DatabaseExcelExportService
{
    internal static async Task<IReadOnlyList<TableInfo>> GetTablesAsync(string connectionString, CancellationToken ct = default)
    {
        using var connection = SqlProviderGuard.CreateConnection(connectionString);
        await SqlProviderGuard.OpenConnectionAsync(connection, ct);
        return OrderTables(await Tables(connection, ct));
    }

    internal static IReadOnlyList<TableInfo> GetTables(OfflineProjectDataSource source) =>
        source.GetTables().Select(table => TableInfo.FromName(table.TableName))
            .OrderBy(table => table.FullName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private static TableInfo[] OrderTables(IEnumerable<TableInfo> tables) =>
        tables.OrderBy(table => table.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(table => table.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(table => table.FullName, StringComparer.Ordinal).ToArray();

    internal const string IndexMetadataProperty = "excelIndexMetadata";

    internal static async Task<JsonNode> CaptureIndexMetadataAsync(string connectionString, CancellationToken ct = default)
    {
        using var connection = SqlProviderGuard.CreateConnection(connectionString);
        await SqlProviderGuard.OpenConnectionAsync(connection, ct);
        return JsonSerializer.SerializeToNode(await Indexes(connection, ct));
    }

    internal static async Task ExportAsync(string connectionString, IReadOnlyList<TableInfo> tables,
        string filePath, CancellationToken ct = default)
    {
        using var connection = SqlProviderGuard.CreateConnection(connectionString);
        await SqlProviderGuard.OpenConnectionAsync(connection, ct);
        var selected = SelectedNames(tables);
        var pks = (await PrimaryKeys(connection, ct)).Where(key => selected.Contains((key.Schema, key.Table))).ToList();
        var fks = (await ForeignKeys(connection, ct)).Where(key => selected.Contains((key.SourceSchema, key.SourceTable))).ToList();
        var indexes = (await Indexes(connection, ct)).Where(index => selected.Contains((index.Schema, index.Table))).ToList();
        await WriteWorkbookAsync(tables, filePath, pks, fks, indexes, "Live SQL Server",
            (zip, id, table) => WriteSqlTableAsync(zip, id, table, connection, ct), ct);
    }

    internal static Task ExportAsync(OfflineProjectDataSource source, IReadOnlyList<TableInfo> tables,
        string filePath, CancellationToken ct = default)
    {
        var captured = DatabaseGraphRelationMaterializer.ReadCapturedSchema(source.Project.Architecture["physicalSchema"]);
        var selected = SelectedNames(tables);
        var keys = tables.Select(table => (Table: table, Metadata: captured?.FindTable(table.FullName)))
            .Where(item => item.Metadata != null).SelectMany(item =>
                item.Metadata.Keys.Select(key => (item.Table, Key: key))).ToList();
        var pks = keys.Where(item => item.Key.IsPrimary).SelectMany(item => item.Key.Columns.Select((column, i) =>
            new PkInfo(item.Table.Schema, item.Table.Name, column, i + 1))).ToList();
        var capturedIndexes = source.Project.Architecture[IndexMetadataProperty]?.Deserialize<List<IndexInfo>>();
        var indexes = capturedIndexes?.Where(index => selected.Contains((index.Schema, index.Table))).ToList()
            ?? keys.SelectMany(item => item.Key.Columns.Select((column, i) =>
                new IndexInfo(item.Table.Schema, item.Table.Name, item.Key.Name, item.Key.IsUnique,
                    item.Key.IsPrimary, column, i + 1, false))).ToList();
        var fks = new List<FkInfo>();
        foreach (var relation in captured?.Relations ?? Enumerable.Empty<DatabaseRelation>())
        {
            if (relation.Kind != DatabaseRelationKind.PhysicalForeignKey) continue;
            var from = TableInfo.FromName(relation.SourceTable);
            var to = TableInfo.FromName(relation.TargetTable);
            if (!selected.Contains((from.Schema, from.Name))) continue;
            for (int i = 0; i < Math.Min(relation.SourceColumns.Count, relation.TargetColumns.Count); i++)
                fks.Add(new(relation.RuleId, from.Schema, from.Name, relation.SourceColumns[i],
                    to.Schema, to.Name, relation.TargetColumns[i], i + 1));
        }

        return WriteWorkbookAsync(tables, filePath, pks, fks, indexes,
            capturedIndexes != null ? "Captured SQL Server metadata" :
                captured == null ? "Physical metadata unavailable in snapshot" : "Captured physical keys and foreign keys",
            (zip, id, table) => WriteOfflineTableAsync(zip, id, table, source, ct), ct);
    }

    private static HashSet<(string Schema, string Table)> SelectedNames(IReadOnlyList<TableInfo> tables) =>
        tables.Select(table => (table.Schema, table.Name)).ToHashSet();

    private static async Task WriteWorkbookAsync(IReadOnlyList<TableInfo> tables, string filePath,
        List<PkInfo> pks, List<FkInfo> fks, List<IndexInfo> indexes, string metadataSource,
        Func<ZipArchive, int, TableInfo, Task> writeTable, CancellationToken ct)
    {
        if (tables.Count == 0) throw new ArgumentException("Выберите хотя бы одну таблицу.", nameof(tables));
        tables = OrderTables(tables);
        var destination = Path.GetFullPath(filePath);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                int count = tables.Count + 4;
                Add(zip, "[Content_Types].xml", ContentTypes(count));
                Add(zip, "_rels/.rels", "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                Add(zip, "xl/workbook.xml", Workbook(tables));
                Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels(count));
                Add(zip, "xl/styles.xml", Styles());
                await WriteSheetAsync(zip, 1, new[] { "Property", "Value" }, new object[][]
                {
                    new object[] { "ExportedAtUtc", DateTime.UtcNow.ToString("O") },
                    new object[] { "TableCount", tables.Count },
                    new object[] { "PrimaryKeyCount", pks.Count },
                    new object[] { "ForeignKeyCount", fks.Count },
                    new object[] { "IndexCount", indexes.Count },
                    new object[] { "MetadataSource", metadataSource },
                    new object[] { "Note", "Export is read-only and does not modify project data." }
                }, ct);
                await WriteSheetAsync(zip, 2, new[] { "Schema", "Table", "Column", "KeyOrdinal" },
                    pks.OrderBy(key => key.Schema, StringComparer.Ordinal).ThenBy(key => key.Table, StringComparer.Ordinal).ThenBy(key => key.Ordinal).Select(key => new object[] { key.Schema, key.Table, key.Column, key.Ordinal }), ct);
                await WriteSheetAsync(zip, 3, new[] { "Constraint", "SourceSchema", "SourceTable", "SourceColumn", "TargetSchema", "TargetTable", "TargetColumn", "KeyOrdinal" },
                    fks.OrderBy(key => key.SourceSchema, StringComparer.Ordinal).ThenBy(key => key.SourceTable, StringComparer.Ordinal).ThenBy(key => key.Name, StringComparer.Ordinal).ThenBy(key => key.Ordinal).Select(key => new object[] { key.Name, key.SourceSchema, key.SourceTable, key.SourceColumn, key.TargetSchema, key.TargetTable, key.TargetColumn, key.Ordinal }), ct);
                await WriteSheetAsync(zip, 4, new[] { "Schema", "Table", "IndexName", "IsUnique", "IsPrimaryKey", "Column", "KeyOrdinal", "IsIncluded" },
                    indexes.OrderBy(index => index.Schema, StringComparer.Ordinal).ThenBy(index => index.Table, StringComparer.Ordinal).ThenBy(index => index.Name, StringComparer.Ordinal).ThenBy(index => index.Ordinal).ThenBy(index => index.Column, StringComparer.Ordinal).Select(index => new object[] { index.Schema, index.Table, index.Name, index.Unique, index.Primary, index.Column, index.Ordinal, index.Included }), ct);

                for (int i = 0; i < tables.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    await writeTable(zip, i + 5, tables[i]);
                }
            }

            ct.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static async Task<List<TableInfo>> Tables(SqlConnection c, CancellationToken ct) { using var q = new SqlCommand("SELECT TABLE_SCHEMA,TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE='BASE TABLE' ORDER BY TABLE_SCHEMA,TABLE_NAME", c); using var r = await q.ExecuteReaderAsync(ct); var a = new List<TableInfo>(); while (await r.ReadAsync(ct)) a.Add(new(r.GetString(0),r.GetString(1))); return a; }
    static async Task<List<FkInfo>> ForeignKeys(SqlConnection c, CancellationToken ct) { const string s="SELECT fk.name,s1.name,t1.name,c1.name,s2.name,t2.name,c2.name,fkc.constraint_column_id FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fkc ON fk.object_id=fkc.constraint_object_id JOIN sys.tables t1 ON fkc.parent_object_id=t1.object_id JOIN sys.schemas s1 ON t1.schema_id=s1.schema_id JOIN sys.columns c1 ON c1.object_id=t1.object_id AND c1.column_id=fkc.parent_column_id JOIN sys.tables t2 ON fkc.referenced_object_id=t2.object_id JOIN sys.schemas s2 ON t2.schema_id=s2.schema_id JOIN sys.columns c2 ON c2.object_id=t2.object_id AND c2.column_id=fkc.referenced_column_id ORDER BY s1.name,t1.name,fk.name,fkc.constraint_column_id"; using var q=new SqlCommand(s,c);using var r=await q.ExecuteReaderAsync(ct);var a=new List<FkInfo>();while(await r.ReadAsync(ct))a.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),Convert.ToInt32(r.GetValue(7))));return a; }
    static async Task<List<PkInfo>> PrimaryKeys(SqlConnection c, CancellationToken ct) { const string s="SELECT s.name,t.name,c.name,ic.key_ordinal FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id JOIN sys.tables t ON i.object_id=t.object_id JOIN sys.schemas s ON t.schema_id=s.schema_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.is_primary_key=1 ORDER BY s.name,t.name,ic.key_ordinal";using var q=new SqlCommand(s,c);using var r=await q.ExecuteReaderAsync(ct);var a=new List<PkInfo>();while(await r.ReadAsync(ct))a.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),Convert.ToInt32(r.GetValue(3))));return a; }
    static async Task<List<IndexInfo>> Indexes(SqlConnection c, CancellationToken ct) { const string s="SELECT s.name,t.name,i.name,i.is_unique,i.is_primary_key,c.name,ic.key_ordinal,ic.is_included_column FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id JOIN sys.tables t ON i.object_id=t.object_id JOIN sys.schemas s ON t.schema_id=s.schema_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.index_id>0 AND i.is_hypothetical=0 ORDER BY s.name,t.name,i.name,ic.key_ordinal,c.column_id";using var q=new SqlCommand(s,c);using var r=await q.ExecuteReaderAsync(ct);var a=new List<IndexInfo>();while(await r.ReadAsync(ct))a.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetBoolean(3),r.GetBoolean(4),r.GetString(5),Convert.ToInt32(r.GetValue(6)),r.GetBoolean(7)));return a; }

    private static async Task WriteSqlTableAsync(ZipArchive zip, int id, TableInfo table,
        SqlConnection connection, CancellationToken ct)
    {
        static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";
        using var command = new SqlCommand($"SELECT * FROM {Quote(table.Schema)}.{Quote(table.Name)}", connection)
        {
            CommandTimeout = 0
        };
        using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        using var writer = await OpenSheetAsync(zip, id, columns);
        int row = 1;
        while (await reader.ReadAsync(ct))
        {
            var values = new object[columns.Length];
            reader.GetValues(values);
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] is DateTime or DateTimeOffset or TimeSpan or byte[])
                    values[i] = JsonSerializer.SerializeToElement(values[i]).GetString();
            }
            await WriteRowAsync(writer, ++row, values);
        }
        await writer.WriteAsync("</sheetData></worksheet>");
    }

    private static Task WriteOfflineTableAsync(ZipArchive zip, int id, TableInfo table,
        OfflineProjectDataSource source, CancellationToken ct)
    {
        var records = source.GetRecords(table.SourceName);
        var columns = (source.GetSchema(table.SourceName)?.Columns.Select(column => column.Name) ?? Enumerable.Empty<string>())
            .Concat(records.SelectMany(record => record.Values.Select(value => value.Key)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        return WriteSheetAsync(zip, id, columns, records.Select(record => columns.Select(column =>
            OfflineCellValue(ProjectClassCatalog.ReadNode(record, column))).ToArray()), ct);
    }

    private static object OfflineCellValue(JsonNode value)
    {
        if (value is not JsonValue scalar) return value?.ToJsonString();
        return scalar.GetValueKind() switch
        {
            JsonValueKind.True or JsonValueKind.False => scalar.GetValue<bool>(),
            JsonValueKind.Number => scalar.TryGetValue<JsonElement>(out var number) ? number : JsonSerializer.SerializeToElement(scalar),
            JsonValueKind.String => scalar.GetValue<string>(),
            _ => scalar.ToString()
        };
    }

    private static async Task WriteSheetAsync(ZipArchive zip, int id, IReadOnlyList<string> columns,
        IEnumerable<object[]> rows, CancellationToken ct)
    {
        using var writer = await OpenSheetAsync(zip, id, columns);
        int row = 1;
        foreach (var values in rows)
        {
            ct.ThrowIfCancellationRequested();
            await WriteRowAsync(writer, ++row, values);
        }
        await writer.WriteAsync("</sheetData></worksheet>");
    }

    private static async Task<StreamWriter> OpenSheetAsync(ZipArchive zip, int id, IReadOnlyList<string> columns)
    {
        if (columns.Count > 16384) throw new InvalidDataException("Таблица превышает ограничение Excel в 16 384 столбца.");
        var entry = zip.CreateEntry($"xl/worksheets/sheet{id}.xml", CompressionLevel.Fastest);
        var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false), 65536);
        try
        {
            await writer.WriteAsync("<?xml version=\"1.0\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            await WriteRowAsync(writer, 1, columns, style: 1);
            return writer;
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    private static async Task WriteRowAsync(StreamWriter writer, int row, IReadOnlyList<object> values, int style = 0)
    {
        if (row > 1048576) throw new InvalidDataException("Таблица превышает ограничение Excel в 1 048 576 строк вместе с заголовком.");
        await writer.WriteAsync($"<row r=\"{row}\">");
        for (int i = 0; i < values.Count; i++)
            await writer.WriteAsync(Cell(values[i], row, i + 1, style));
        await writer.WriteAsync("</row>");
    }

    static string Cell(object value, int row, int col, int style = 0) =>
        SpreadsheetXml.Cell(value, row, col, style, CultureInfo.InvariantCulture);
    // Sheet names are cut to 31 characters by Safe(); two long tables can collapse to the same name,
    // which makes Excel report the workbook as corrupted. Add a numeric suffix on collision.
    static List<string> UniqueSheetNames(List<string> names){var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var result=new List<string>(names.Count);foreach(var name in names){var candidate=name;for(int i=2;!used.Add(candidate);i++){var suffix="_"+i;candidate=(name.Length+suffix.Length>31?name[..(31-suffix.Length)]:name)+suffix;}result.Add(candidate);}return result;}
    static string Safe(string s){s=new string((s??"Лист").Select(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'||c==' '?c:'_').ToArray());return string.IsNullOrWhiteSpace(s)?"Лист":s.Length>31?s[..31]:s;}
    static string ContentTypes(int n)=>$"<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>{string.Concat(Enumerable.Range(1,n).Select(i=>$"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"))}</Types>";
    static string Workbook(IReadOnlyList<TableInfo> t){var n=new[]{"__SchemaInfo","__PrimaryKeys","__ForeignKeys","__Indexes"}.Concat(t.Select(x=>Safe(x.Schema+"_"+x.Name))).ToList();n=UniqueSheetNames(n);var b=new StringBuilder("<?xml version=\"1.0\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");for(int i=0;i<n.Count;i++)b.Append($"<sheet name=\"{Esc(n[i])}\" sheetId=\"{i+1}\" r:id=\"rId{i+1}\"/>");return b.Append("</sheets></workbook>").ToString();}
    static string WorkbookRels(int n)=>$"<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{string.Concat(Enumerable.Range(1,n).Select(i=>$"<Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>"))}<Relationship Id=\"rId{n+1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>";
    static string Styles()=>"<?xml version=\"1.0\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs></styleSheet>";
    internal sealed record TableInfo(string Schema, string Name, string OriginalName = null)
    {
        public string FullName => $"{Schema}.{Name}";
        public string SourceName => OriginalName ?? FullName;

        public static TableInfo FromName(string name)
        {
            int separator = name.IndexOf('.');
            return separator < 0 ? new("dbo", name, name) : new(name[..separator], name[(separator + 1)..], name);
        }
    }

    record FkInfo(string Name,string SourceSchema,string SourceTable,string SourceColumn,string TargetSchema,string TargetTable,string TargetColumn,int Ordinal); record PkInfo(string Schema,string Table,string Column,int Ordinal); record IndexInfo(string Schema,string Table,string Name,bool Unique,bool Primary,string Column,int Ordinal,bool Included);
}
