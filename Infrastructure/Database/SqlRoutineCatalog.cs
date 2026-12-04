using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Configurator.Core.Projects;
using Microsoft.Data.SqlClient;

namespace Configurator.Infrastructure.Database;

internal sealed record SqlRoutineParameter(string Name, string Type, bool Output)
{
    internal string Label => $"{Name} ({Type}{(Output ? ", OUTPUT" : "")})";
}

internal sealed record SqlRoutine(string Schema, string Name, string Kind, List<SqlRoutineParameter> Parameters)
{
    public string Label => $"{Schema}.{Name} — {(Kind == "P" ? "процедура" : "функция")}";
    internal string QualifiedName => Quote(Schema) + "." + Quote(Name);

    private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";
}

internal static class SqlRoutineCatalog
{
    internal static async Task<List<SqlRoutine>> ReadAsync(string connectionString, string database, CancellationToken ct)
    {
        using var connection = SqlProviderGuard.CreateConnection(connectionString);
        await OpenAsync(connection, database, ct).ConfigureAwait(false);
        using var command = new SqlCommand("""
            SELECT o.object_id, s.name, o.name, RTRIM(o.type), p.name, t.name, p.is_output
            FROM sys.objects AS o
            JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            LEFT JOIN sys.parameters AS p ON p.object_id = o.object_id AND p.parameter_id > 0
            LEFT JOIN sys.types AS t ON t.user_type_id = p.user_type_id
            WHERE o.is_ms_shipped = 0 AND o.type IN ('P', 'FN', 'IF', 'TF')
            ORDER BY s.name, o.name, o.object_id, p.parameter_id
            """, connection);
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var routines = new List<SqlRoutine>();
        SqlRoutine current = null;
        int? currentId = null;
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            int id = reader.GetInt32(0);
            if (id != currentId)
            {
                currentId = id;
                current = new SqlRoutine(reader.GetString(1), reader.GetString(2), reader.GetString(3), new());
                routines.Add(current);
            }
            if (!reader.IsDBNull(4))
                current.Parameters.Add(new SqlRoutineParameter(reader.GetString(4), reader.GetString(5), reader.GetBoolean(6)));
        }
        return routines;
    }

    internal static async Task<(List<DataTable> Tables, bool Truncated)> InvokeAsync(
        string connectionString, string database, SqlRoutine routine, IReadOnlyList<string> values, CancellationToken ct)
    {
        using var connection = SqlProviderGuard.CreateConnection(connectionString);
        await OpenAsync(connection, database, ct).ConfigureAwait(false);
        using var command = new SqlCommand { Connection = connection, CommandTimeout = 120 };
        if (routine.Kind == "P")
        {
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = routine.QualifiedName;
            await Task.Run(() => SqlCommandBuilder.DeriveParameters(command), ct).ConfigureAwait(false);
            var parameters = command.Parameters.Cast<SqlParameter>()
                .Where(parameter => parameter.Direction != ParameterDirection.ReturnValue).ToArray();
            if (!parameters.Select(parameter => parameter.ParameterName)
                .SequenceEqual(routine.Parameters.Select(parameter => parameter.Name), StringComparer.Ordinal))
                throw new InvalidOperationException("Состав параметров изменился. Обновите список.");

            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.Direction == ParameterDirection.Output) continue;
                if (parameter.SqlDbType is SqlDbType.Structured or SqlDbType.Udt)
                    throw new NotSupportedException($"Параметр {parameter.ParameterName} требует структурированного значения.");
                parameter.Value = ConvertValue(parameter, values[i]);
            }
        }
        else
        {
            var names = Enumerable.Range(0, values.Count).Select(index => "@value" + index).ToArray();
            string invocation = routine.QualifiedName + "(" + string.Join(", ", names) + ")";
            command.CommandText = routine.Kind == "FN" ? $"SELECT {invocation} AS [Результат]" : $"SELECT * FROM {invocation}";
            for (int i = 0; i < names.Length; i++)
                command.Parameters.Add(names[i], SqlDbType.NVarChar, -1).Value = (object)values[i] ?? DBNull.Value;
        }

        var tables = new List<DataTable>();
        int remaining = DatabaseService.FreeSqlMaxResultRows;
        bool truncated = false;
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            do
            {
                if (reader.FieldCount == 0) continue;
                var table = new DataTable($"Результат {tables.Count + 1}");
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    string name = reader.GetName(i);
                    if (string.IsNullOrEmpty(name)) name = $"Столбец {i + 1}";
                    string unique = name;
                    for (int suffix = 2; !usedNames.Add(unique); suffix++) unique = $"{name}_{suffix}";
                    table.Columns.Add(unique, reader.GetFieldType(i));
                }
                tables.Add(table);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if (remaining == 0)
                    {
                        truncated = true;
                        break;
                    }
                    var row = new object[reader.FieldCount];
                    reader.GetValues(row);
                    table.Rows.Add(row);
                    remaining--;
                }
            } while (await reader.NextResultAsync(ct).ConfigureAwait(false));
        }

        var outputs = command.Parameters.Cast<SqlParameter>()
            .Where(parameter => parameter.Direction != ParameterDirection.Input).ToArray();
        if (outputs.Length > 0)
        {
            var outputTable = new DataTable("Выходные значения");
            outputTable.Columns.Add("Параметр");
            outputTable.Columns.Add("Значение", typeof(object));
            foreach (var parameter in outputs)
                outputTable.Rows.Add(parameter.Direction == ParameterDirection.ReturnValue ? "Код возврата" : parameter.ParameterName,
                    parameter.Value ?? DBNull.Value);
            tables.Add(outputTable);
        }
        return (tables, truncated);
    }

    private static object ConvertValue(SqlParameter parameter, string value)
    {
        if (value == null) return DBNull.Value;
        return parameter.SqlDbType switch
        {
            SqlDbType.Bit when value is "0" or "1" => value == "1",
            SqlDbType.UniqueIdentifier => Guid.Parse(value),
            SqlDbType.Time => TimeSpan.Parse(value),
            SqlDbType.DateTimeOffset => DateTimeOffset.Parse(value),
            SqlDbType.Binary or SqlDbType.VarBinary or SqlDbType.Image =>
                Convert.FromHexString(value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value),
            _ => value
        };
    }

    private static async Task OpenAsync(SqlConnection connection, string database, CancellationToken ct)
    {
        await SqlProviderGuard.OpenConnectionAsync(connection, ct).ConfigureAwait(false);
        if (!string.Equals(connection.Database, database, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Не удалось открыть базу «{database}».");
    }
}
