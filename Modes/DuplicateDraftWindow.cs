using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Configurator;

internal partial class DuplicateDraftWindow : Window
{
    private readonly DataTable drafts;
    private readonly DataRow[] originals;
    private readonly string sourceNameColumn;
    private IGrouping<string, DataColumn> group;
    private readonly Func<DataRow, string, Task<List<LookupOption>>> suggestOptions;
    private bool accepted;
    private int errors;
    private readonly Func<Task> assignAddresses;
    private readonly string addressField;
    private string[] assignedPlcs;
    private readonly Func<string> validate;
    private readonly Dictionary<string,List<LookupOption>> lookups;

    internal static Task<bool> EditAsync(Window owner, string className, DataTable drafts, DataRow[] originals,
        IReadOnlyList<IGrouping<string, DataColumn>> groups, Func<string> validate,
        Dictionary<string, List<LookupOption>> lookups, Func<Task> assignAddresses = null, string addressField = null,
        bool isInput = false, Func<DataRow, string, Task<List<LookupOption>>> suggestOptions = null, string sourceNameColumn = "Name")
    {
        var dialog = new DuplicateDraftWindow(className, drafts, originals, groups, validate, lookups,
            assignAddresses, addressField, isInput, suggestOptions, sourceNameColumn) { Owner = owner };
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => result.TrySetResult(dialog.accepted);
        dialog.Show();
        return result.Task;
    }

    private DuplicateDraftWindow(string className, DataTable drafts, DataRow[] originals,
        IReadOnlyList<IGrouping<string, DataColumn>> groups, Func<string> validate,
        Dictionary<string, List<LookupOption>> lookups, Func<Task> assignAddresses, string addressField,
        bool isInput, Func<DataRow, string, Task<List<LookupOption>>> suggestOptions, string sourceNameColumn)
    {
        this.sourceNameColumn = sourceNameColumn;
        this.suggestOptions = suggestOptions;
        this.assignAddresses = assignAddresses;
        this.addressField = addressField;
        this.validate = validate;
        this.lookups = lookups ?? new(StringComparer.OrdinalIgnoreCase);
        this.drafts = drafts;
        this.originals = originals ?? drafts.Copy().Rows.Cast<DataRow>().ToArray();
        InitializeComponent();
        PickAddresses.Content = isInput ? "Подобрать свободные входы" : "Подобрать свободные выходы";
        PickAddresses.Visibility = assignAddresses == null ? Visibility.Collapsed : Visibility.Visible;
        Width = Math.Min(1800, SystemParameters.WorkArea.Width * 0.99);
        Height = SystemParameters.WorkArea.Height - 12;
        Title = $"Дублирование {className} · {drafts.Rows.Count}";
        Create.Content = "Проверить изменения";
        Groups.ItemsSource = groups;
        Groups.SelectedItem = groups.FirstOrDefault(g => g.Any(c => c.ColumnName == "Name")) ?? groups.FirstOrDefault();
    }

    private void GroupChanged(object sender, SelectionChangedEventArgs e)
    {
        group = Groups.SelectedItem as IGrouping<string, DataColumn>;
        Render();
        FieldScroll.ScrollToTop();
    }

    private IEnumerable<DataColumn> ReplaceableFields => group?.Where(c =>
        c.DataType == typeof(string) && !c.ReadOnly && !lookups.ContainsKey(c.ColumnName))
        ?? Enumerable.Empty<DataColumn>();

    private void Render()
    {
        Rows.Children.Clear();
        Heading.Text = group?.Key ?? "Нет полей для копирования";
        ReplaceBar.Visibility = ReplaceableFields.Any() ? Visibility.Visible : Visibility.Collapsed;
        if (group != null)
            foreach (var field in group) RenderField(field);
        UpdateCount(null, null);
    }

    private void RenderField(DataColumn field)
    {
        var caption = new TextBlock
        {
            Text = field.ColumnName + (field.ReadOnly ? " · только чтение" : ""),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        var heading = new Border
        {
            Child = caption,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 8, 0, 2),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        heading.SetResourceReference(Border.BackgroundProperty, "BrushBase");
        heading.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
        Rows.Children.Add(heading);
        for (int i = 0; i < drafts.Rows.Count; i++)
        {
            var source = originals[i];
            var row = drafts.Rows[i];
            string title = source.Table.Columns.Contains(sourceNameColumn) ? Convert.ToString(source[sourceNameColumn]) : "";
            var cells = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(8,1,0,1) };
            var identity = new StackPanel { Margin = new Thickness(0,0,8,0), VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(title) ? $"Объект {i+1}" : title, FontWeight = FontWeights.SemiBold });
            var context = new List<string>();
            if (source.Table.Columns.Contains("PLC")) context.Add($"PLC {source["PLC"]}");
            if (source.Table.Columns.Contains("Record")) context.Add($"Record {source["Record"]}");
            var detail = new TextBlock { Text = string.Join(" · ",context), FontSize = 12 };
            detail.SetResourceReference(TextBlock.ForegroundProperty,"BrushTextSecondary");
            identity.Children.Add(detail);
            cells.Children.Add(identity);
            string original = source.IsNull(field.ColumnName) ? "—" : Convert.ToString(source[field.ColumnName]);
            var originalCell = new TextBlock { Text = original, ToolTip = original, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 2, 6, 2) };
            var originalOutline = OutlineValue(originalCell, "BrushDuplicateSource");
            originalOutline.Margin = new Thickness(0, 0, 8, 0);
            cells.Children.Add(originalOutline);
            if (!field.ReadOnly && !MsTypeCatalog.IsField(field.ColumnName) && lookups.TryGetValue(field.ColumnName, out var choices))
            {
                var column = field;
                var current = Convert.ToString(row[column]);
                var options = choices.ToList();
                if (!options.Any(o => o.Key == current)) options.Add(new LookupOption { Key = current, Display = current.Length == 0 ? "—" : current });
                var picker = new ComboBox { Padding = new Thickness(6, 2, 8, 2), ItemsSource = options, DisplayMemberPath = nameof(LookupOption.Display),
                    SelectedValuePath = nameof(LookupOption.Key), SelectedValue = current };
                picker.SelectionChanged += (_,_) =>
                {
                    if (picker.SelectedValue is string key)
                        row[column] = key.Length == 0 && column.DataType != typeof(string) ? DBNull.Value : key;
                };
                System.Windows.Automation.AutomationProperties.SetName(picker, $"{field.ColumnName}, копия {i + 1}");
                picker.SetResourceReference(Control.BackgroundProperty, "BrushDuplicateCopyFill");
                cells.Children.Add(OutlineValue(picker, "BrushDuplicateCopy"));
                Rows.Children.Add(cells);
                continue;
            }
            var input = new TextBox { Padding = new Thickness(6, 2, 6, 2), Text = Convert.ToString(row[field]), IsReadOnly = field.ReadOnly || field.DataType == typeof(byte[]) };
            System.Windows.Automation.AutomationProperties.SetName(input, $"{field.ColumnName}, копия {i + 1}");
            input.SetResourceReference(Control.BackgroundProperty, "BrushDuplicateCopyFill");
            bool invalid = false;
            if (!input.IsReadOnly) input.TextChanged += (_,_) =>
            {
                bool failed = false;
                try { row[field] = input.Text.Length == 0 && field.DataType != typeof(string) ? DBNull.Value : input.Text; }
                catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
                { failed = true; }
                if (failed != invalid) errors += failed ? 1 : -1;
                invalid = failed;
                Groups.IsEnabled = Create.IsEnabled = PickAddresses.IsEnabled = errors == 0;
                UpdateCount(null, null);
                if (failed) Status.Text = $"Проверьте значение поля {field.ColumnName} ({field.DataType.Name})";
            };
            bool msType = MsTypeCatalog.IsField(field.ColumnName);
            bool address = drafts.Columns.Contains("PLC") && PlcAddressCatalog.IsSuggestedField(field.ColumnName);
            var editor = !input.IsReadOnly && suggestOptions != null && (msType || address)
                ? InputPlaceholder.WithAddressList(input, input, () => suggestOptions(row, field.ColumnName), msType)
                : ProjectModeView.CreateCardFieldEditor(field, input);
            var outline = OutlineValue(editor, "BrushDuplicateCopy");
            if (field.ReadOnly)
            {
                void RefreshValue(object sender, DataColumnChangeEventArgs args)
                {
                    if (args.Row == row && args.Column == field) input.Text = Convert.ToString(args.ProposedValue);
                }
                outline.Loaded += (_, _) => drafts.ColumnChanged += RefreshValue;
                outline.Unloaded += (_, _) => drafts.ColumnChanged -= RefreshValue;
            }
            cells.Children.Add(outline);
            Rows.Children.Add(cells);
        }
    }

    private static Border OutlineValue(FrameworkElement child, string brushKey)
    {
        var outline = new Border { Child = child, BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(1) };
        outline.SetResourceReference(Border.BorderBrushProperty, brushKey);
        outline.SetResourceReference(Border.BackgroundProperty, brushKey + "Fill");
        return outline;
    }

    private void UpdateCount(object sender, TextChangedEventArgs e)
    {
        if (Apply == null || Status == null) return;
        var fields = ReplaceableFields.ToArray();
        int matches = FindText.Text.Length == 0 ? 0 : drafts.Rows.Cast<DataRow>().Sum(row =>
            fields.Count(field => row[field] is string value && value.Contains(FindText.Text, StringComparison.Ordinal)));
        Apply.IsEnabled = matches > 0 && errors == 0;
        Status.Text = errors != 0 ? "Исправьте недопустимые значения в группе." :
            fields.Length > 0 && FindText.Text.Length > 0 ? $"Совпадений в полях группы: {matches}" : "";
    }

    private void Replace(object sender, RoutedEventArgs e)
    {
        if (!Apply.IsEnabled) return;
        foreach (var field in ReplaceableFields)
            foreach (DataRow row in drafts.Rows)
                if (row[field] is string value)
                    row[field] = value.Replace(FindText.Text, NewText.Text, StringComparison.Ordinal);
        Render();
    }

    private void Cancel(object sender, RoutedEventArgs e) => Close();

    private async void AssignAddresses(object sender, RoutedEventArgs e)
    {
        if (assignAddresses == null || errors != 0) return;
        Editor.IsEnabled = Create.IsEnabled = PickAddresses.IsEnabled = false;
        Status.Text = "Проверка карты адресов PLC…";
        try
        {
            await assignAddresses();
            if (!IsVisible) return;
            assignedPlcs = drafts.Rows.Cast<DataRow>().Select(r => Convert.ToString(r["PLC"])).ToArray();
            var addressGroup = Groups.Items.Cast<IGrouping<string, DataColumn>>()
                .FirstOrDefault(g => g.Any(c => c.ColumnName == addressField));
            if (ReferenceEquals(Groups.SelectedItem, addressGroup)) Render();
            else Groups.SelectedItem = addressGroup;
            Status.Text = $"Подобрано адресов: {drafts.Rows.Count}";
        }
        catch (Exception ex) { Status.Text = Infrastructure.UserErrorMessage.Format(ex); }
        finally { Editor.IsEnabled = Create.IsEnabled = PickAddresses.IsEnabled = true; }
    }

    private void GoBack(object sender, RoutedEventArgs e)
    {
        Review.Visibility = Back.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        PickAddresses.Visibility = assignAddresses == null ? Visibility.Collapsed : Visibility.Visible;
        Create.Content = "Проверить изменения";
        UpdateCount(null,null);
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (errors != 0) return;
        if (assignedPlcs != null && !assignedPlcs.SequenceEqual(drafts.Rows.Cast<DataRow>().Select(r => Convert.ToString(r["PLC"]))))
        {
            Status.Text = "PLC изменён. Подберите адреса для нового PLC.";
            return;
        }
        string issue = validate?.Invoke();
        if (!string.IsNullOrEmpty(issue)) { Status.Text = issue; return; }
        if (Review.IsVisible)
        {
            accepted = true;
            Close();
            return;
        }
        Summary.Children.Clear();
        Summary.RowDefinitions.Clear();
        for (int i = 0; i < drafts.Rows.Count; i++)
        {
            var source = originals[i];
            var draft = drafts.Rows[i];
            string name = source.Table.Columns.Contains(sourceNameColumn) ? Convert.ToString(source[sourceNameColumn]) : "";
            var heading = $"Копия {i+1} · {name}";
            if (drafts.Columns.Contains("PLC")) heading += $" · PLC {draft["PLC"]}";
            if (drafts.Columns.Contains("Record")) heading += $" · Record {draft["Record"]}";
            if (i % 2 == 0) Summary.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var content = new StackPanel();
            var card = new Border { Child = content, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Margin = new Thickness(4), Padding = new Thickness(12,8,12,8) };
            card.SetResourceReference(Border.BorderBrushProperty,"BrushBorder");
            card.SetResourceReference(Border.BackgroundProperty,"BrushBase");
            Grid.SetColumn(card,i % 2);
            Grid.SetRow(card,i / 2);
            if (drafts.Rows.Count == 1) Grid.SetColumnSpan(card,2);
            Summary.Children.Add(card);
            content.Children.Add(new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,6) });
            int changes = 0;
            foreach (DataColumn column in drafts.Columns)
            {
                var before = source[column.ColumnName];
                var after = draft[column];
                if (!(assignedPlcs != null && column.ColumnName == addressField) &&
                    System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(before,after)) continue;
                string Show(object v) => v == DBNull.Value ? "NULL" : v is string text && text.Length == 0 ? "«»" : Convert.ToString(v);
                content.Children.Add(new TextBlock { FontSize = 17, Margin = new Thickness(4,2,0,3), Text = $"{column.ColumnName}    {Show(before)}  →  {Show(after)}", TextWrapping = TextWrapping.Wrap });
                changes++;
            }
            if (changes == 0) content.Children.Add(new TextBlock { FontSize = 17, Text = "Значения исходного объекта" });
        }
        Editor.Visibility = PickAddresses.Visibility = Visibility.Collapsed;
        Review.Visibility = Back.Visibility = Visibility.Visible;
        Create.Content = $"Создать копии ({drafts.Rows.Count})";
        Status.Text = "";
    }
}
