using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using InputKey = System.Windows.Input.Key;
using InputKeyEventArgs = System.Windows.Input.KeyEventArgs;
using InputMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using InputMouseButtonState = System.Windows.Input.MouseButtonState;
using Forms = System.Windows.Forms;

namespace ConradSensor;

public partial class SettingsWindow : Window
{
    private AppSettings _settings;
    private bool _applying;
    private GpuControlState? _gpuControlState;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = AppSettingsService.Normalize(settings);
        PopulateOptions();
        ApplySettings(_settings);
    }

    public event EventHandler<AppSettings>? SettingsChanged;
    public event EventHandler? ResetSettingsRequested;
    internal event EventHandler<GpuControlRequest>? GpuControlApplyRequested;


    public void ApplySettings(AppSettings settings)
    {
        _settings = AppSettingsService.Normalize(settings);
        _applying = true;
        try
        {
            Select(IntervalCombo, _settings.RefreshIntervalSeconds);
            Select(StartupCombo, _settings.StartupBehavior);
            Select(DockCornerCombo, _settings.DockCorner);
            AlwaysOnTopToggle.IsChecked = _settings.DockedAlwaysOnTop;
            StartWithWindowsToggle.IsChecked = _settings.StartWithWindows;
            ThemeColorPreview.Background = new SolidColorBrush(
                (Color)System.Windows.Media.ColorConverter.ConvertFromString(
                    _settings.ThemeColorHex));
            ThemeColorHexText.Text = _settings.ThemeColorHex;
        }
        finally
        {
            _applying = false;
        }
    }

    internal void SetGpuControlLoading()
    {
        GpuControlStatusText.Text = "Connexion au pilote NVIDIA…";
        GpuControlStatusDot.Fill = new SolidColorBrush(
            Color.FromRgb(0x61, 0x6D, 0x7E));
        FanManualToggle.IsEnabled = false;
        FanSlider.IsEnabled = false;
        ThermalSlider.IsEnabled = false;
        ApplyGpuControlButton.IsEnabled = false;
    }

    internal void ApplyGpuControlState(GpuControlState state)
    {
        _gpuControlState = state;
        _applying = true;
        try
        {
            GpuControlStatusText.Text = state.Status;
            GpuControlStatusDot.Fill = new SolidColorBrush(
                state.Available
                    ? Color.FromRgb(0x58, 0xF0, 0xAE)
                    : Color.FromRgb(0xE4, 0x6A, 0x78));

            FanManualToggle.IsChecked =
                state.FanControlSupported && !state.FanAuto;
            FanSlider.Minimum = state.FanControlSupported
                ? state.FanMinPercent
                : 0;
            FanSlider.Maximum = state.FanControlSupported
                ? state.FanMaxPercent
                : 100;
            FanSlider.Value = state.FanControlSupported
                ? Math.Clamp(
                    state.FanPercent,
                    state.FanMinPercent,
                    state.FanMaxPercent)
                : 0;
            FanManualToggle.IsEnabled =
                state.Available && state.FanControlSupported;

            ThermalSlider.Minimum = state.ThermalControlSupported
                ? state.ThermalMinCelsius
                : 0;
            ThermalSlider.Maximum = state.ThermalControlSupported
                ? state.ThermalMaxCelsius
                : 100;
            ThermalSlider.Value = state.ThermalControlSupported
                ? Math.Clamp(
                    state.ThermalLimitCelsius,
                    state.ThermalMinCelsius,
                    state.ThermalMaxCelsius)
                : 0;
            ThermalSlider.IsEnabled =
                state.Available && state.ThermalControlSupported;
            ApplyGpuControlButton.IsEnabled =
                state.Available &&
                (state.FanControlSupported ||
                 state.ThermalControlSupported);
        }
        finally
        {
            _applying = false;
        }

        UpdateGpuControlLabels();
    }

    internal void ShowGpuControlError(string message)
    {
        GpuControlStatusText.Text = message;
        GpuControlStatusDot.Fill = new SolidColorBrush(
            Color.FromRgb(0xE4, 0x6A, 0x78));
        ApplyGpuControlButton.IsEnabled =
            _gpuControlState?.Available == true;
    }

    private void GpuControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_applying)
        {
            return;
        }

        UpdateGpuControlLabels();
    }

    private void UpdateGpuControlLabels()
    {
        var state = _gpuControlState;
        var manual = FanManualToggle.IsChecked == true;
        FanSlider.IsEnabled =
            state?.Available == true &&
            state.FanControlSupported &&
            manual;
        FanValueText.Text = manual
            ? $"{(int)Math.Round(FanSlider.Value)} %"
            : "AUTO";
        FanRangeText.Text = state?.FanControlSupported == true
            ? $"Plage native : {state.FanMinPercent}–{state.FanMaxPercent} % · Auto disponible"
            : "Contrôle des ventilateurs indisponible";
        ThermalValueText.Text = state?.ThermalControlSupported == true
            ? $"{(int)Math.Round(ThermalSlider.Value)} °C"
            : "—";
        ThermalRangeText.Text = state?.ThermalControlSupported == true
            ? $"Plage native : {state.ThermalMinCelsius}–{state.ThermalMaxCelsius} °C · confirmation Windows"
            : "Cible thermique indisponible";
    }

    private void ApplyGpuControlButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_gpuControlState?.Available != true)
        {
            return;
        }

        var request = new GpuControlRequest(
            FanManual: FanManualToggle.IsChecked == true,
            FanPercent: (int)Math.Round(FanSlider.Value),
            ThermalLimitCelsius:
                (int)Math.Round(ThermalSlider.Value));

        ApplyGpuControlButton.IsEnabled = false;
        GpuControlStatusText.Text = "Application native en cours…";
        GpuControlApplyRequested?.Invoke(this, request);
    }

    private void PopulateOptions()
    {
        SetItems(IntervalCombo,
        [
            new Option<int>(1, "Toutes les secondes"),
            new Option<int>(2, "Toutes les 2 secondes"),
            new Option<int>(5, "Toutes les 5 secondes")
        ]);
        SetItems(StartupCombo,
        [
            new Option<StartupBehavior>(StartupBehavior.FullWindow, "Fenêtre complète"),
            new Option<StartupBehavior>(StartupBehavior.Docked, "Vue dockée"),
            new Option<StartupBehavior>(StartupBehavior.TrayOnly, "Zone de notification"),
            new Option<StartupBehavior>(StartupBehavior.LastUsedView, "Dernière vue utilisée")
        ]);
        SetItems(DockCornerCombo,
        [
            new Option<DockCorner>(DockCorner.TopLeft, "En haut à gauche"),
            new Option<DockCorner>(DockCorner.TopRight, "En haut à droite"),
            new Option<DockCorner>(DockCorner.BottomLeft, "En bas à gauche"),
            new Option<DockCorner>(DockCorner.BottomRight, "En bas à droite")
        ]);
    }

    private void Control_Changed(object sender, RoutedEventArgs e)
    {
        if (_applying ||
            Selected<int>(IntervalCombo) is not { } interval ||
            Selected<StartupBehavior>(StartupCombo) is not { } startup ||
            Selected<DockCorner>(DockCornerCombo) is not { } corner)
        {
            return;
        }

        var updated = AppSettingsService.Normalize(_settings with
        {
            RefreshIntervalSeconds = interval,
            StartupBehavior = startup,
            DockCorner = corner,
            DockedAlwaysOnTop = AlwaysOnTopToggle.IsChecked == true,
            StartWithWindows = StartWithWindowsToggle.IsChecked == true
        });
        if (updated == _settings)
        {
            return;
        }

        _settings = updated;
        SettingsChanged?.Invoke(this, updated);
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e) =>
        ResetSettingsRequested?.Invoke(this, EventArgs.Empty);

    private void ThemeColorButton_Click(object sender, RoutedEventArgs e)
    {
        var current = System.Drawing.ColorTranslator.FromHtml(_settings.ThemeColorHex);
        using var picker = new Forms.ColorDialog
        {
            AllowFullOpen = true,
            AnyColor = true,
            FullOpen = true,
            Color = current
        };
        if (picker.ShowDialog() != Forms.DialogResult.OK)
        {
            return;
        }

        var selected = $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
        var updated = AppSettingsService.Normalize(_settings with { ThemeColorHex = selected });
        if (updated == _settings)
        {
            return;
        }

        _settings = updated;
        ApplySettings(updated);
        SettingsChanged?.Invoke(this, updated);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, InputMouseButtonEventArgs e)
    {
        if (e.LeftButton == InputMouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, InputKeyEventArgs e)
    {
        if (e.Key == InputKey.Escape)
        {
            Close();
        }
    }

    private static void SetItems<T>(ComboBox comboBox, IEnumerable<Option<T>> options)
    {
        comboBox.Items.Clear();
        foreach (var option in options)
        {
            comboBox.Items.Add(option);
        }
    }

    private static void Select<T>(ComboBox comboBox, T value)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<Option<T>>()
            .FirstOrDefault(option => EqualityComparer<T>.Default.Equals(option.Value, value));
    }

    private static T? Selected<T>(ComboBox comboBox) where T : struct =>
        comboBox.SelectedItem is Option<T> option ? option.Value : null;

    private sealed record Option<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }
}
