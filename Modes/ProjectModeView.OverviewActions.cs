using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Configurator;

public partial class ProjectModeView
{
    private enum OverviewAction { Duplicate, Delete, Copy, Paste }

    private bool _overviewActionActive;

    private ObjectItem[] GetOverviewSelection() => ObjectList.SelectedItems.OfType<ObjectItem>().ToArray();

    private ConfigurationItem FindOverviewPasteClass()
    {
        if (_copiedObject is not { } copy || copy.Generation != _workspaceGeneration) return null;
        return ConfigurationList.Items.OfType<ConfigurationItem>().FirstOrDefault(item =>
            item.Class?.PrimaryStorage != null && item.Class.Name == copy.ClassName &&
            item.Class.PrimaryStorage.TableName == copy.Table);
    }

    private bool CanRunOverviewAction(OverviewAction action)
    {
        if (_configurationKind != ConfigurationKind.AllClasses || _overviewActionActive || _loadingAllClasses ||
            _workspace == null) return false;
        if (action == OverviewAction.Paste)
            return !_workspace.IsReadOnly && UserAuthorizationService.Has(Permission.AddData) &&
                FindOverviewPasteClass()?.Class.Name.Equals("Matrix", StringComparison.OrdinalIgnoreCase) == false;
        var selection = GetOverviewSelection();
        if (selection.Length == 0 || selection.Any(item => item.SourceClass == null || item.OverviewIdentity.Count == 0))
            return false;
        if (action == OverviewAction.Copy) return selection.Length == 1;
        return !_workspace.IsReadOnly && selection.All(item =>
            !item.SourceClass.Name.Equals("Matrix", StringComparison.OrdinalIgnoreCase)) &&
            UserAuthorizationService.Has(action == OverviewAction.Delete ? Permission.DeleteData : Permission.AddData);
    }

    private void AddOverviewMenuItems(ContextMenu menu)
    {
        var openClass = new MenuItem { Header = "Открыть класс", IsEnabled = ObjectList.SelectedItem is ObjectItem };
        openClass.Click += (_, _) => OpenClassFromOverview();
        menu.Items.Add(openClass);
        Add("Дублировать", OverviewAction.Duplicate, HotkeyAction.ObjectDuplicate);
        Add("Удалить", OverviewAction.Delete, HotkeyAction.ProjectItemDelete);
        Add("Копировать", OverviewAction.Copy, HotkeyAction.ObjectCopy);
        Add("Вставить", OverviewAction.Paste, HotkeyAction.ObjectPaste);

        void Add(string title, OverviewAction action, HotkeyAction shortcut)
        {
            var item = new MenuItem
            {
                Header = title,
                IsEnabled = CanRunOverviewAction(action),
                InputGestureText = HotkeySettings.Current[shortcut].ToString()
            };
            item.Click += async (_, _) => await RunOverviewActionAsync(action);
            menu.Items.Add(item);
        }
    }

    private async Task HandleOverviewShortcutAsync(KeyEventArgs e)
    {
        var shortcuts = HotkeySettings.Current;
        if (shortcuts.Matches(HotkeyAction.ProjectItemDelete, e))
        {
            Mode3DeleteShortcut.Handle(e, CanRunOverviewAction(OverviewAction.Delete), RunOverviewDelete);
            return;
        }

        OverviewAction? action = shortcuts.Matches(HotkeyAction.ObjectCopy, e) ? OverviewAction.Copy
            : shortcuts.Matches(HotkeyAction.ObjectPaste, e) ? OverviewAction.Paste
            : shortcuts.Matches(HotkeyAction.ObjectDuplicate, e) ? OverviewAction.Duplicate : null;
        if (action is not { } operation || !CanRunOverviewAction(operation)) return;
        e.Handled = true;
        if (!e.IsRepeat) await RunOverviewActionAsync(operation);
    }

    private async void RunOverviewDelete() => await RunOverviewActionAsync(OverviewAction.Delete);

    private async Task RunOverviewActionAsync(OverviewAction action)
    {
        if (!CanRunOverviewAction(action)) return;
        var overview = ConfigurationList.SelectedItem;
        var workspace = _workspace;
        var selection = GetOverviewSelection();
        var groups = selection.GroupBy(item => item.SourceClass).ToArray();
        _overviewActionActive = true;
        object routedSelection = overview;
        try
        {
            if (action == OverviewAction.Paste)
            {
                routedSelection = FindOverviewPasteClass();
                if (routedSelection is ConfigurationItem target && await ActivateOverviewClassAsync(target))
                    await PasteCopiedObjectAsync();
                return;
            }

            foreach (var group in groups)
            {
                if (!ReferenceEquals(workspace, _workspace) || !ReferenceEquals(ConfigurationList.SelectedItem, routedSelection)) return;
                var target = ConfigurationList.Items.OfType<ConfigurationItem>()
                    .FirstOrDefault(item => ReferenceEquals(item.Class, group.Key));
                if (target == null) return;
                routedSelection = target;
                if (!await ActivateOverviewClassAsync(target) || !ReferenceEquals(workspace, _workspace)) return;

                var items = new List<ObjectItem>();
                foreach (var source in group)
                {
                    var matches = ObjectList.Items.OfType<ObjectItem>().Where(item =>
                        item.RowIndex >= 0 && item.RowIndex < _objects.Rows.Count &&
                        source.OverviewIdentity.Keys.All(_objects.Columns.Contains) &&
                        HasKey(_objects.Rows[item.RowIndex], source.OverviewIdentity)).Take(2).ToArray();
                    if (matches.Length != 1)
                        throw new InvalidOperationException($"Объект «{source.Name}» изменился или больше недоступен. Обновите список.");
                    items.Add(matches[0]);
                }

                ObjectList.SelectedItems.Clear();
                foreach (var item in items) ObjectList.SelectedItems.Add(item);
                if (ObjectList.SelectedItems.Count != items.Count) return;

                if (action == OverviewAction.Copy)
                {
                    CopySelectedObject();
                    return;
                }

                bool committed = false;
                void RecordCommit(ChangeJournalEntry entry) => committed |=
                    string.Equals(entry.Source, target.Class.PrimaryStorage.TableName, StringComparison.OrdinalIgnoreCase);
                ChangeJournalRequested += RecordCommit;
                try
                {
                    if (action == OverviewAction.Duplicate) await DuplicateListAsync();
                    else if (!_deletingSelection && DeleteObjectItem.IsEnabled)
                    {
                        _deletingSelection = true;
                        try { await DeleteObjectAsync(false); }
                        finally { _deletingSelection = false; }
                    }
                }
                finally { ChangeJournalRequested -= RecordCommit; }

                if (!committed) break;
            }
        }
        catch (Exception ex)
        {
            Infrastructure.ModernDialog.Show(Infrastructure.UserErrorMessage.Format(ex), "Все классы",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _overviewActionActive = false;
            if (ReferenceEquals(workspace, _workspace) && ReferenceEquals(ConfigurationList.SelectedItem, routedSelection) &&
                !ReferenceEquals(routedSelection, overview) && overview != null)
                ConfigurationList.SelectedItem = overview;
        }
    }

    private async Task<bool> ActivateOverviewClassAsync(ConfigurationItem target)
    {
        ConfigurationList.SelectedItem = target;
        if (!ReferenceEquals(ClassList.SelectedItem, target.Class)) return false;
        await _classSelectionLoad;
        return _configurationKind == ConfigurationKind.Class && ReferenceEquals(_selectedClass, target.Class);
    }
}
