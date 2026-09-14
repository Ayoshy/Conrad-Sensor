using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using InputMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;

namespace ConradSensor;

public partial class MainWindow : Window
{
    private const double FullWidth = 480;
    private const double FullHeight = 650;
    private const double DockedWidth = 390;
    private const double DockedHeight = 124;
    private const double DockMargin = 12;
    private AppSettings _settings;
    private bool _fullTopmost;
    private double _fullLeft = double.NaN;
    private double _fullTop = double.NaN;
    private bool _heatwaveActive;

    public event EventHandler? RefreshRequested;
    public event EventHandler? HideRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? HeatwaveRequested;
    public event EventHandler? ViewChanged;

    public MainWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = AppSettingsService.Normalize(settings);
        ApplyTheme();
        RenderCoreCards([]);
    }

    public bool IsDocked { get; private set; }

    internal void SetLoading()
    {
        RefreshButton.IsEnabled = false;
        StatusText.Text = "LECTURE DES CAPTEURS";
        StatusDetailText.Text = "Initialisation…";
    }

    internal void SetRefreshing(bool refreshing) => RefreshButton.IsEnabled = !refreshing;

    internal void Render(TemperatureSnapshot snapshot)
    {
        RefreshButton.IsEnabled = true;
        var assessment = ThermalAssessment.From(snapshot);
        var accent = Brush(assessment.AccentHex);

        StatusBorder.Background = Brush(assessment.SurfaceHex);
        StatusBorder.BorderBrush = Brush(assessment.BorderHex);
        StatusDot.Fill = accent;
        StatusText.Foreground = accent;
        StatusText.Text = assessment.Label;
        StatusDetailText.Text = assessment.Detail;
        HottestText.Foreground = accent;
        HottestText.Text = SensorFormatting.Temperature(snapshot.HottestCelsius);

        CpuTemperatureText.Text = SensorFormatting.Temperature(snapshot.CpuPackageCelsius);
        CpuTemperatureText.Foreground = TemperatureBrush(snapshot.CpuPackageCelsius, isGpu: false);
        CpuLoadText.Text = $"{SensorFormatting.Percent(snapshot.CpuLoadPercent)} charge";
        CpuTemperatureBar.Value = Math.Clamp(snapshot.CpuPackageCelsius ?? 0, 0, 100);
        CpuTemperatureBar.Foreground = TemperatureBrush(snapshot.CpuPackageCelsius, isGpu: false);

        GpuTemperatureText.Text = SensorFormatting.Temperature(snapshot.GpuCelsius);
        GpuTemperatureText.Foreground = TemperatureBrush(snapshot.GpuCelsius, isGpu: true);
        GpuLoadText.Text = $"{SensorFormatting.Percent(snapshot.GpuLoadPercent)} charge";
        GpuTemperatureBar.Value = Math.Clamp(snapshot.GpuCelsius ?? 0, 0, 100);
        GpuTemperatureBar.Foreground = TemperatureBrush(snapshot.GpuCelsius, isGpu: true);

        HottestCoreText.Text = SensorFormatting.Temperature(snapshot.CpuHottestCoreCelsius);
        GpuFanText.Text = SensorFormatting.Percent(snapshot.GpuFanPercent);
        GpuPowerText.Text = SensorFormatting.Watts(snapshot.GpuPowerWatts);
        DockCpuTemperatureText.Text = SensorFormatting.Temperature(snapshot.CpuPackageCelsius);
        DockCpuTemperatureText.Foreground = TemperatureBrush(snapshot.CpuPackageCelsius, isGpu: false);
        DockGpuTemperatureText.Text = SensorFormatting.Temperature(snapshot.GpuCelsius);
        DockGpuTemperatureText.Foreground = TemperatureBrush(snapshot.GpuCelsius, isGpu: true);
        DockGpuFanText.Text = SensorFormatting.Percent(snapshot.GpuFanPercent);

        RenderCoreCards(snapshot.CpuCores);
    }

    internal void ShowError(string message)
    {
        RefreshButton.IsEnabled = true;
        StatusBorder.Background = Brush("#2A181A");
        StatusBorder.BorderBrush = Brush("#613139");
        StatusDot.Fill = Brush("#FF7B72");
        StatusText.Foreground = Brush("#FF9A93");
        StatusText.Text = "LECTURE IMPOSSIBLE";
        StatusDetailText.Text = message;
        HottestText.Text = "—";
        DockCpuTemperatureText.Text = "—";
        DockGpuTemperatureText.Text = "—";
        DockGpuFanText.Text = "—";
    }

    internal void SetHeatwaveState(bool active, bool busy = false)
    {
        _heatwaveActive = active;
        var background = active
            ? Brush("#4A2618")
            : Brush("#00FFFFFF");
        var foreground = active
            ? Brush("#FF8A4C")
            : Brush("#9BA6B5");
        var tooltip = busy
            ? "Application du mode canicule…"
            : active
                ? "Désactiver le mode canicule"
                : "Activer le mode canicule";

        foreach (var button in new[]
                 {
                     HeatwaveButton,
                     DockHeatwaveButton
                 })
        {
            button.IsEnabled = !busy;
            button.Background = background;
            button.Foreground = foreground;
            button.ToolTip = tooltip;
        }
    }

    internal void ShowHeatwaveError(string message)
    {
        SetHeatwaveState(_heatwaveActive);
        HeatwaveButton.ToolTip = message;
        DockHeatwaveButton.ToolTip = message;
        StatusBorder.Background = Brush("#2A181A");
        StatusBorder.BorderBrush = Brush("#613139");
        StatusDot.Fill = Brush("#FF7B72");
        StatusText.Foreground = Brush("#FF9A93");
        StatusText.Text = "MODE CANICULE IMPOSSIBLE";
        StatusDetailText.Text = message;
    }

    internal void ApplySettings(AppSettings settings)
    {
        _settings = AppSettingsService.Normalize(settings);
        ApplyTheme();
        if (IsDocked)
        {
            Topmost = _settings.DockedAlwaysOnTop;
            PositionDockedWindow();
        }
    }

    internal void SetDockedMode(bool docked)
    {
        if (docked == IsDocked)
        {
            if (docked)
            {
                PositionDockedWindow();
            }

            return;
        }

        if (docked)
        {
            EnterDockedMode();
        }
        else
        {
            ExitDockedMode();
        }

        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RenderCoreCards(IReadOnlyList<CoreTemperature> cores)
    {
        CoreGrid.Children.Clear();
        var cells = cores.Count == 0
            ? Enumerable.Range(1, 6)
                .Select(index => new CoreTemperature($"Cœur {index}", double.NaN))
                .ToArray()
            : cores.Take(6).ToArray();

        for (var index = 0; index < cells.Length; index++)
        {
            var core = cells[index];
            var value = double.IsNaN(core.Celsius)
                ? "—"
                : SensorFormatting.Temperature(core.Celsius);
            var foreground = double.IsNaN(core.Celsius)
                ? Brush("#DCE3EC")
                : TemperatureBrush(core.Celsius, isGpu: false);
            var margin = (index % 3) switch
            {
                0 => new Thickness(0, 0, 6, 7),
                1 => new Thickness(3, 0, 3, 7),
                _ => new Thickness(6, 0, 0, 7)
            };

            var panel = new Grid();
            panel.ColumnDefinitions.Add(new ColumnDefinition());
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            panel.Children.Add(new TextBlock
            {
                Text = core.Name,
                Foreground = Brush("#8C97A8"),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center
            });
            var valueBlock = new TextBlock
            {
                Text = value,
                Foreground = foreground,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(valueBlock, 1);
            panel.Children.Add(valueBlock);

            CoreGrid.Children.Add(new Border
            {
                Background = Brush("#D9161C25"),
                BorderBrush = Brush("#293240"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(11, 9, 11, 9),
                Margin = margin,
                Child = panel
            });
        }
    }

    private static SolidColorBrush TemperatureBrush(double? value, bool isGpu)
    {
        if (value is null)
        {
            return Brush("#DCE3EC");
        }

        var hotThreshold = isGpu ? 84 : 90;
        const int warmThreshold = 76;
        return value >= hotThreshold
            ? Brush("#FF7B72")
            : value >= warmThreshold
                ? Brush("#FFBE55")
                : Brush("#55E6A5");
    }

    private static SolidColorBrush Brush(string hex) =>
        new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));

    private void ApplyTheme()
    {
        var accent = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(
            _settings.ThemeColorHex);
        WindowFrame.Background = new SolidColorBrush(Blend(
            System.Windows.Media.Color.FromRgb(0x0C, 0x10, 0x16), accent, 0.14));
        WindowFrame.BorderBrush = new SolidColorBrush(Blend(
            System.Windows.Media.Color.FromRgb(0x34, 0x40, 0x4F), accent, 0.22));
        BrandBadge.Background = new SolidColorBrush(accent);
        ThemeGlow.Fill = new RadialGradientBrush(
            System.Windows.Media.Color.FromArgb(0x42, accent.R, accent.G, accent.B),
            System.Windows.Media.Color.FromArgb(0x00, accent.R, accent.G, accent.B));
    }

    private static System.Windows.Media.Color Blend(
        System.Windows.Media.Color baseColor,
        System.Windows.Media.Color accent,
        double amount) =>
        System.Windows.Media.Color.FromRgb(
            (byte)Math.Round(baseColor.R + ((accent.R - baseColor.R) * amount)),
            (byte)Math.Round(baseColor.G + ((accent.G - baseColor.G) * amount)),
            (byte)Math.Round(baseColor.B + ((accent.B - baseColor.B) * amount)));

    private void TitleBar_MouseLeftButtonDown(object sender, InputMouseButtonEventArgs e)
    {
        if (!IsDocked && e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void TopmostButton_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _fullTopmost = Topmost;
        TopmostButton.Content = Topmost ? "◆" : "◇";
        TopmostButton.Foreground = Topmost ? Brush("#55E6A5") : Brush("#9BA6B5");
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) =>
        RefreshRequested?.Invoke(this, EventArgs.Empty);

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void HeatwaveButton_Click(object sender, RoutedEventArgs e) =>
        HeatwaveRequested?.Invoke(this, EventArgs.Empty);

    private void ToggleDockButton_Click(object sender, RoutedEventArgs e) =>
        SetDockedMode(!IsDocked);

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        HideRequested?.Invoke(this, EventArgs.Empty);

    private void EnterDockedMode()
    {
        if (IsLoaded)
        {
            _fullLeft = Left;
            _fullTop = Top;
        }
        else
        {
            _fullLeft = double.NaN;
            _fullTop = double.NaN;
        }

        _fullTopmost = Topmost;
        IsDocked = true;
        FullView.Visibility = Visibility.Collapsed;
        WindowFrame.Margin = new Thickness(8);
        WindowFrame.CornerRadius = new CornerRadius(16);
        DockedView.Visibility = Visibility.Visible;
        Width = DockedWidth;
        Height = DockedHeight;
        Topmost = _settings.DockedAlwaysOnTop;
        PositionDockedWindow();
    }

    private void ExitDockedMode()
    {
        IsDocked = false;
        DockedView.Visibility = Visibility.Collapsed;
        FullView.Visibility = Visibility.Visible;
        WindowFrame.Margin = new Thickness(16);
        WindowFrame.CornerRadius = new CornerRadius(22);
        Width = FullWidth;
        Height = FullHeight;
        Topmost = _fullTopmost;
        TopmostButton.Content = Topmost ? "◆" : "◇";
        TopmostButton.Foreground = Topmost ? Brush("#55E6A5") : Brush("#9BA6B5");

        if (double.IsFinite(_fullLeft) && double.IsFinite(_fullTop))
        {
            Left = _fullLeft;
            Top = _fullTop;
        }
        else
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Left + ((workArea.Width - Width) / 2);
            Top = workArea.Top + ((workArea.Height - Height) / 2);
        }
    }

    private void PositionDockedWindow()
    {
        if (!IsLoaded)
        {
            Loaded += PositionAfterLoad;
            return;
        }

        var helper = new WindowInteropHelper(this);
        var screen = Forms.Screen.FromHandle(helper.Handle);
        var source = PresentationSource.FromVisual(this);
        var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var topLeft = transform.Transform(new System.Windows.Point(
            screen.WorkingArea.Left,
            screen.WorkingArea.Top));
        var bottomRight = transform.Transform(new System.Windows.Point(
            screen.WorkingArea.Right,
            screen.WorkingArea.Bottom));
        var right = bottomRight.X - Width - DockMargin;
        var bottom = bottomRight.Y - Height - DockMargin;

        (Left, Top) = _settings.DockCorner switch
        {
            DockCorner.TopLeft => (topLeft.X + DockMargin, topLeft.Y + DockMargin),
            DockCorner.BottomLeft => (topLeft.X + DockMargin, bottom),
            DockCorner.BottomRight => (right, bottom),
            _ => (right, topLeft.Y + DockMargin)
        };
    }

    private void PositionAfterLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= PositionAfterLoad;
        if (IsDocked)
        {
            PositionDockedWindow();
        }
    }
}
