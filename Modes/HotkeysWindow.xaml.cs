using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Configurator;

public partial class HotkeysWindow : Window
{
    private readonly HotkeySettings _settings;
    private readonly List<HotkeyRow> _rows;
    private HotkeyRow _capturing;

    public HotkeysWindow() : this(HotkeySettings.Current) { }

    internal HotkeysWindow(HotkeySettings settings)
    {
        _settings = settings;
        _rows = HotkeySettings.Definitions.Select(definition => new HotkeyRow(definition, _settings[definition.Action])).ToList();
        InitializeComponent();
        var view = new ListCollectionView(_rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HotkeyRow.Scope)));
        KeysGrid.ItemsSource = view;
        ValidateDraft();
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: HotkeyRow row } button) return;
        bool start = !ReferenceEquals(_capturing, row);
        EndCapture();
        if (!start) return;
        _capturing = row;
        row.Update(row.Gesture, capturing: true);
        button.Focus();
        ShowFeedback($"Введите сочетание для команды «{row.Name}».");
    }

    private void Capture_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_capturing != null && sender is Button button && ReferenceEquals(button.DataContext, _capturing))
            EndCapture();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing is not { } row) return;

        var key = HotkeyGesture.ReadKey(e);
        if (key == Key.Tab || key == Key.Escape && row.Definition.Default.Key != Key.Escape)
        {
            EndCapture();
            e.Handled = key == Key.Escape;
            return;
        }
        e.Handled = true;
        if (e.IsRepeat || HotkeyGesture.IsModifier(key)) return;

        var gesture = new HotkeyGesture(key, e.KeyboardDevice.Modifiers);
        if (!gesture.IsAllowed(row.Definition.Default))
        {
            ShowFeedback("Сочетание зарезервировано. Попробуйте сочетание с Ctrl или Alt либо функциональную клавишу.");
            return;
        }
        row.Update(gesture);
        EndCapture();
    }

    private void EndCapture()
    {
        if (_capturing != null) _capturing.Update(_capturing.Gesture);
        _capturing = null;
        ValidateDraft();
    }

    private void Defaults_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows) row.Update(row.Definition.Default);
        EndCapture();
    }

    private Dictionary<HotkeyAction, HotkeyGesture> Draft() =>
        _rows.ToDictionary(row => row.Definition.Action, row => row.Gesture);

    private void ValidateDraft()
    {
        var error = HotkeySettings.Validate(Draft());
        SaveButton.IsEnabled = error == null;
        ShowFeedback(error ?? "Конфликтов нет.");
    }

    private void ShowFeedback(string message)
    {
        Feedback.Text = message;
        UIElementAutomationPeer.FromElement(Feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings.Save(Draft());
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            ShowFeedback(ex is InvalidOperationException ? ex.Message : "Не удалось сохранить сочетания. Проверьте доступ к папке настроек.");
        }
    }

    private sealed class HotkeyRow(HotkeyDefinition definition, HotkeyGesture gesture) : INotifyPropertyChanged
    {
        public HotkeyDefinition Definition { get; } = definition;
        public string Scope => Definition.Context switch
        {
            HotkeyContext.All or HotkeyContext.Lookups => "Вся программа",
            HotkeyContext.Blocks => "Режим 4 · FB-блоки",
            HotkeyContext.Batch => "Окно массового ввода",
            var context when (context & (HotkeyContext.Table | HotkeyContext.DatabaseTree)) != 0 => "Режим 1 · Таблицы данных",
            _ => "Режим 3 · Объекты и программы"
        };
        public string Section => Definition.Section;
        public string Name => Definition.Name;
        public HotkeyGesture Gesture { get; private set; } = gesture;
        public string Caption => _capturing ? "Нажмите клавиши…" : Gesture.ToString();

        private bool _capturing;

        public event PropertyChangedEventHandler PropertyChanged;

        public void Update(HotkeyGesture value, bool capturing = false)
        {
            Gesture = value;
            _capturing = capturing;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Caption)));
        }
    }
}
