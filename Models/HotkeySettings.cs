using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace Configurator;

internal enum HotkeyAction
{
    Undo,
    TableAdd, TableCopy, TablePaste, TableDuplicate, TableDelete, DisconnectDatabase,
    ObjectAdd, ObjectCopy, ObjectPaste, ObjectDuplicate,
    AssemblyDuplicate, // Kept to read hotkey files saved before Objects was removed.
    ObjectSave, ProjectItemDelete,
    BlockDelete, LookupRowDelete,
    BatchAdd, BatchDelete, BatchAccept, BatchCancel
}

[Flags]
internal enum HotkeyContext
{
    Table = 1, DatabaseTree = 2, Objects = 4, Programs = 16,
    Blocks = 32, Lookups = 64, Batch = 128,
    All = Table | DatabaseTree | Objects | Programs | Blocks | Lookups | Batch
}

internal readonly record struct HotkeyGesture(Key Key, ModifierKeys Modifiers = ModifierKeys.None)
{
    internal static Key ReadKey(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key;

    internal static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    internal bool IsAllowed(HotkeyGesture defaultGesture)
    {
        const ModifierKeys allowedModifiers = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;
        if ((Modifiers & ~allowedModifiers) != ModifierKeys.None ||
            Key is Key.None or Key.Tab or Key.System or Key.ImeProcessed or Key.DeadCharProcessed ||
            !Enum.IsDefined(Key) || IsModifier(Key)) return false;

        // Leave Windows shortcuts and the menu/context-menu keys available.
        if (Key == Key.F10 && Modifiers is (ModifierKeys.None or ModifierKeys.Shift) ||
            Modifiers.HasFlag(ModifierKeys.Alt) && (Key is Key.F4 or Key.Space ||
                Key == Key.Delete && Modifiers.HasFlag(ModifierKeys.Control)) ||
            Key == Key.Escape && Modifiers != ModifierKeys.None) return false;

        if (Key is >= Key.F1 and <= Key.F24) return true;
        if (Modifiers == ModifierKeys.None) return this == defaultGesture;
        // A Shift-only letter or number is still normal text input.
        return (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != ModifierKeys.None;
    }

    public override string ToString()
    {
        string key = Key switch
        {
            Key.Enter => "Enter",
            Key.Escape => "Esc",
            _ => new KeyConverter().ConvertToInvariantString(Key) ?? Key.ToString()
        };
        return (Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl + " : "") +
            (Modifiers.HasFlag(ModifierKeys.Alt) ? "Alt + " : "") +
            (Modifiers.HasFlag(ModifierKeys.Shift) ? "Shift + " : "") + key;
    }
}

internal sealed record HotkeyDefinition(HotkeyAction Action, string Section, string Name, HotkeyContext Context, HotkeyGesture Default);

internal sealed class HotkeySettings
{
    internal static readonly IReadOnlyList<HotkeyDefinition> Definitions =
    [
        new(HotkeyAction.Undo, "Проект", "Отменить действие через журнал", HotkeyContext.All, new(Key.Z, ModifierKeys.Control)),

        new(HotkeyAction.TableAdd, "Таблица данных", "Добавить строку", HotkeyContext.Table | HotkeyContext.DatabaseTree, new(Key.N, ModifierKeys.Control)),
        new(HotkeyAction.TableCopy, "Таблица данных", "Копировать строки", HotkeyContext.Table, new(Key.C, ModifierKeys.Control)),
        new(HotkeyAction.TablePaste, "Таблица данных", "Вставить данные", HotkeyContext.Table, new(Key.V, ModifierKeys.Control)),
        new(HotkeyAction.TableDuplicate, "Таблица данных", "Дублировать строку", HotkeyContext.Table, new(Key.D, ModifierKeys.Control)),
        new(HotkeyAction.TableDelete, "Таблица данных", "Удалить строки", HotkeyContext.Table, new(Key.Delete)),
        new(HotkeyAction.DisconnectDatabase, "Дерево баз", "Убрать подключение из списка", HotkeyContext.DatabaseTree, new(Key.Delete)),

        new(HotkeyAction.ObjectAdd, "Объекты проекта", "Добавить объект", HotkeyContext.Objects | HotkeyContext.Programs, new(Key.N, ModifierKeys.Control)),
        new(HotkeyAction.ObjectCopy, "Объекты проекта", "Копировать объект", HotkeyContext.Objects, new(Key.C, ModifierKeys.Control)),
        new(HotkeyAction.ObjectPaste, "Объекты проекта", "Вставить копию объекта", HotkeyContext.Objects, new(Key.V, ModifierKeys.Control)),
        new(HotkeyAction.ObjectDuplicate, "Объекты проекта", "Дублировать объект", HotkeyContext.Objects, new(Key.D, ModifierKeys.Control)),
        new(HotkeyAction.ObjectSave, "Объекты проекта", "Сохранить объект", HotkeyContext.Objects | HotkeyContext.Programs, new(Key.S, ModifierKeys.Control)),
        new(HotkeyAction.ProjectItemDelete, "Объекты и программы", "Удалить выбранный элемент", HotkeyContext.Objects | HotkeyContext.Programs, new(Key.Delete)),
        new(HotkeyAction.BlockDelete, "Редактор FB-блоков", "Удалить блок", HotkeyContext.Blocks, new(Key.Delete)),
        new(HotkeyAction.LookupRowDelete, "Справочники", "Удалить строку справочника", HotkeyContext.Lookups, new(Key.Delete)),

        new(HotkeyAction.BatchAdd, "Массовый ввод", "Добавить строку ввода", HotkeyContext.Batch, new(Key.Insert)),
        new(HotkeyAction.BatchDelete, "Массовый ввод", "Удалить строку ввода", HotkeyContext.Batch, new(Key.Delete)),
        new(HotkeyAction.BatchAccept, "Массовый ввод", "Добавить введённые объекты", HotkeyContext.Batch, new(Key.Enter, ModifierKeys.Control)),
        new(HotkeyAction.BatchCancel, "Массовый ввод", "Отменить редактирование или закрыть окно", HotkeyContext.Batch, new(Key.Escape))
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static HotkeySettings Current { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Configurator", "Hotkeys.json"));

    private readonly string _path;
    private Dictionary<HotkeyAction, HotkeyGesture> _bindings;

    internal HotkeySettings(string path)
    {
        _path = path;
        _bindings = Read();
    }

    internal HotkeyGesture this[HotkeyAction action] => _bindings[action];

    internal bool Matches(HotkeyAction action, KeyEventArgs e, ModifierKeys? modifiers = null) =>
        this[action] == new HotkeyGesture(HotkeyGesture.ReadKey(e), modifiers ?? e.KeyboardDevice.Modifiers);

    internal static string Validate(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings)
    {
        for (int i = 0; i < Definitions.Count; i++)
        {
            var entry = Definitions[i];
            if (!bindings.TryGetValue(entry.Action, out var gesture) || !gesture.IsAllowed(entry.Default))
                return $"Для команды «{entry.Name}» выберите другое сочетание.";

            for (int j = 0; j < i; j++)
            {
                var other = Definitions[j];
                if ((entry.Context & other.Context) != 0 && gesture == bindings[other.Action])
                    return $"Сочетание {gesture} назначено командам «{other.Name}» и «{entry.Name}» в общей области действия.";
            }
        }
        return null;
    }

    internal void Save(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings)
    {
        if (Validate(bindings) is { } error) throw new InvalidOperationException(error);

        var snapshot = new Dictionary<HotkeyAction, HotkeyGesture>(bindings);
        Directory.CreateDirectory(Path.GetDirectoryName(_path));
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot, JsonOptions));
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        _bindings = snapshot;
    }

    private Dictionary<HotkeyAction, HotkeyGesture> Read()
    {
        var defaults = Definitions.ToDictionary(entry => entry.Action, entry => entry.Default);
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<HotkeyAction, HotkeyGesture>>(File.ReadAllText(_path), JsonOptions);
            if (saved != null)
            {
                var effective = Definitions.ToDictionary(entry => entry.Action, entry => saved.GetValueOrDefault(entry.Action, entry.Default));
                if (Validate(effective) == null) return effective;
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine(ex);
        }
        return defaults;
    }
}
