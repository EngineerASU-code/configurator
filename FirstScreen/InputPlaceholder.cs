using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Configurator;

internal static class InputPlaceholder
{
    internal static int FieldOrder(string name) => name.ToUpperInvariant() switch { "RECORD" => 0, "PLC" => 1, _ => 2 };

    internal static bool IsFlag(ColumnInfo column)
    {
        var name = column.Name.Replace("_", "");
        return (column.DataType.ToLowerInvariant() is "bit" or "boolean") ||
            (column.DataType.ToLowerInvariant() is "int" or "bigint" or "tinyint" or "smallint" or "int32" or "int64" or "byte" or "int16") &&
            ((name.StartsWith("Use", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("User", StringComparison.Ordinal)) ||
             name.Equals("Archiving", StringComparison.OrdinalIgnoreCase) || name.Equals("Archieving", StringComparison.OrdinalIgnoreCase));
    }

    internal static string EmptyHint(ColumnInfo col)
    {
        if (col.HasDefault) return "DEFAULT";
        return col.DataType.ToLowerInvariant() switch
        {
            "int" or "bigint" or "smallint" or "tinyint" or "decimal" or "numeric" or
            "money" or "smallmoney" or "real" or "float" => "0",
            _ => "—"
        };
    }

    internal static Grid WrapField(TextBox input, ColumnInfo column)
    {
        string hint = EmptyHint(column);
        if (hint == "0") input.Tag = hint;
        var editor = Wrap(input, new TextBlock { Text = hint });
        editor.HorizontalAlignment = HorizontalAlignment.Stretch;
        return editor;
    }

    internal static string FieldValue(TextBox input) =>
        input.Text.Length == 0 && input.Tag is string fallback ? fallback : input.Text;

    internal static Grid Lookup(ComboBox picker)
    {
        var host = new Grid();
        var hint = new TextBlock { Text = "—",
            Margin = new Thickness(10, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
        hint.Visibility = picker.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
        picker.SelectionChanged += (_, _) => hint.Visibility = picker.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
        host.Children.Add(picker);
        host.Children.Add(hint);
        return host;
    }

    internal static Border Flag(ColumnInfo col, TextBox textBox)
    {
        var halves = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = 2 };
        var frame = new Border { Height = 30, BorderThickness = new Thickness(1), Child = halves };
        frame.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "BrushPanel");
        bool refreshing = false;
        foreach (var value in new[] { "0", "1" })
        {
            var button = new RadioButton { Tag = value, Content = value == "1" ? "Да" : "Нет",
                BorderThickness = new Thickness(value == "1" ? 1 : 0, 0, 0, 0) };
            button.SetResourceReference(FrameworkElement.StyleProperty, "RowFlagSegment");
            System.Windows.Automation.AutomationProperties.SetName(button, col.Name + " — " + button.Content);
            button.Checked += (_, _) => { if (!refreshing) textBox.Text = value; };
            halves.Children.Add(button);
        }
        void Refresh()
        {
            if (refreshing) return;
            refreshing = true;
            string raw = textBox.Text.Trim();
            bool isMsNo = col.Name.Equals("MS_NO", StringComparison.OrdinalIgnoreCase);
            bool on = raw.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                (isMsNo && raw.Equals("NO", StringComparison.OrdinalIgnoreCase)) ||
                (long.TryParse(raw, out long number) && number != 0);
            if (!isMsNo) textBox.Text = on ? "1" : "0";
            ((RadioButton)halves.Children[0]).IsChecked = !on;
            ((RadioButton)halves.Children[1]).IsChecked = on;
            refreshing = false;
        }
        textBox.TextChanged += (_, _) => Refresh();
        Refresh();
        return frame;
    }
    internal static Grid WithAddressList(FrameworkElement editor, TextBox input, Func<Task<List<LookupOption>>> load, bool msType = false, Func<LookupOption, FrameworkElement> preview = null, string initialMsTypeName = null)
    {
        var host = new Grid { Width = editor.Width };
        editor.Width = double.NaN;
        input.Width = double.NaN;
        editor.HorizontalAlignment = HorizontalAlignment.Stretch;
        host.ColumnDefinitions.Add(new ColumnDefinition());
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        host.Children.Add(editor);
        var button = new Button { Content = "▾", Width = 28, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), FontSize = 14, ToolTip = msType ? "Значения MS_Type этого класса" : "Свободные адреса выбранного PLC" };
        Grid.SetColumn(button, 1);
        host.Children.Add(button);
        string initialCode = input.Text;
        Dictionary<string, string> labels = null;
        TextBlock caption = null;
        if (msType)
        {
            caption = new TextBlock
            {
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(input.Padding.Left + 3, 0, 5, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            caption.SetBinding(TextBlock.BackgroundProperty, new System.Windows.Data.Binding(nameof(Control.Background)) { Source = input });
            caption.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = input });
            host.Children.Add(caption);
            input.TextChanged += (_, _) => RefreshCaption();
            input.IsKeyboardFocusWithinChanged += (_, _) => RefreshCaption();
            RefreshCaption();
        }

        void RefreshCaption()
        {
            string code = input.Text.Trim();
            string display = string.Equals(code, initialCode.Trim(), StringComparison.OrdinalIgnoreCase)
                ? MsTypeCatalog.Format(code, initialMsTypeName) : code;
            if (string.Equals(display, code, StringComparison.OrdinalIgnoreCase) && labels != null)
                display = labels.GetValueOrDefault(code, code);
            caption.Text = display;
            caption.Visibility = !input.IsKeyboardFocusWithin && display != code ? Visibility.Visible : Visibility.Collapsed;
        }

        async Task<List<LookupOption>> LoadOptionsAsync()
        {
            var options = await load();
            if (caption != null)
            {
                labels = options?.ToDictionary(option => option.Key, option => option.Display, StringComparer.OrdinalIgnoreCase);
                RefreshCaption();
            }
            return options;
        }

        EnableSuggestions(host, input, button, LoadOptionsAsync);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            var menu = new ContextMenu { PlacementTarget = host, MaxHeight = 260, MinWidth = host.ActualWidth, VerticalOffset = 3, Placement = PlacementMode.Bottom };
            menu.SetResourceReference(FrameworkElement.StyleProperty, "AddressChoiceMenu");
            try
            {
                var options = await LoadOptionsAsync();
                if (!button.IsLoaded) return;
                foreach (var option in options ?? new List<LookupOption>())
                {
                    var item = new MenuItem { Header = (object)preview?.Invoke(option) ?? option.Display };
                    item.Click += (_, _) => input.Text = option.Key;
                    menu.Items.Add(item);
                }
                if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = msType ? "У класса пока нет значений MS_Type" : "Нет доступных адресов", IsEnabled = false });
                menu.IsOpen = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if (button.IsLoaded)
                {
                    menu.Items.Add(new MenuItem { Header = msType ? "Не удалось загрузить значения MS_Type" : "Не удалось загрузить адреса", IsEnabled = false });
                    menu.IsOpen = true;
                }
            }
            finally { button.IsEnabled = true; }
        };
        return host;
    }

    private static void EnableSuggestions(Grid host, TextBox input, Button button, Func<Task<List<LookupOption>>> load)
    {
        var list = new ListBox { DisplayMemberPath = nameof(LookupOption.Display), Focusable = false };
        list.SetResourceReference(FrameworkElement.StyleProperty, "AddressSuggestions");
        var popup = new Popup { PlacementTarget = host, Placement = PlacementMode.Bottom, VerticalOffset = 3, Child = list };
        host.Children.Add(popup);
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        Task<List<LookupOption>> optionsTask = null;
        int revision = 0;

        void Dismiss()
        {
            revision++;
            delay.Stop();
            popup.IsOpen = false;
            optionsTask = null;
        }

        void ShowMatches(List<LookupOption> options)
        {
            string query = input.Text.Trim();
            var matches = options.Where(option => option.Display.Contains(query, StringComparison.OrdinalIgnoreCase)
                || option.Key.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            list.SelectedIndex = -1;
            list.ItemsSource = matches;
            list.MinWidth = host.ActualWidth;
            popup.IsOpen = matches.Count > 0;
            if (popup.IsOpen) list.ScrollIntoView(matches[0]);
        }

        void Choose(LookupOption option)
        {
            Dismiss();
            input.Text = option.Key;
            input.CaretIndex = input.Text.Length;
            delay.Stop();
        }

        delay.Tick += async (_, _) =>
        {
            delay.Stop();
            int request = revision;
            try
            {
                var loading = optionsTask ??= load();
                var options = await loading;
                if (request != revision || !input.IsKeyboardFocused) return;
                if (options is { Count: > 0 }) ShowMatches(options);
                else optionsTask = null;
            }
            catch (Exception ex)
            {
                if (request == revision) optionsTask = null;
                System.Diagnostics.Debug.WriteLine(ex);
            }
        };
        input.TextChanged += (_, _) =>
        {
            revision++;
            delay.Stop();
            if (!input.IsKeyboardFocused || input.IsReadOnly || !button.IsEnabled || string.IsNullOrWhiteSpace(input.Text))
            {
                popup.IsOpen = false;
                return;
            }

            if (optionsTask is { IsCompletedSuccessfully: true } && optionsTask.Result is { Count: > 0 } options)
                ShowMatches(options);
            else
                delay.Start();
        };
        input.LostKeyboardFocus += (_, _) => Dismiss();
        input.Unloaded += (_, _) => Dismiss();
        button.Click += (_, _) => Dismiss();

        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = popup.IsOpen;
                Dismiss();
                return;
            }
            if (!popup.IsOpen) return;

            if (e.Key == Key.Enter)
            {
                if (list.SelectedItem is LookupOption option)
                {
                    Choose(option);
                    e.Handled = true;
                }
                else Dismiss();
            }
            else if (e.Key is Key.Up or Key.Down)
            {
                int index = list.SelectedIndex;
                list.SelectedIndex = e.Key == Key.Down
                    ? Math.Min(index + 1, list.Items.Count - 1)
                    : index < 0 ? list.Items.Count - 1 : Math.Max(index - 1, 0);
                list.ScrollIntoView(list.SelectedItem);
                e.Handled = true;
            }
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem { Content: LookupOption option })
            {
                Choose(option);
                e.Handled = true;
            }
        };
    }

    public static Grid Wrap(TextBox input, TextBlock hint)
    {
        var host = new Grid { Width = input.Width, HorizontalAlignment = HorizontalAlignment.Center };
        input.VerticalContentAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        hint.FontSize = input.FontSize;
        hint.FontFamily = input.FontFamily;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(input.Padding.Left + input.BorderThickness.Left + 3, 0, 4, 0);
        hint.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
        void Refresh() => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        input.TextChanged += (_, _) => Refresh();
        Refresh();
        host.Children.Add(input);
        host.Children.Add(hint);
        return host;
    }
}
