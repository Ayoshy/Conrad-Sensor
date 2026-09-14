using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ConradSensor;

internal sealed class TrayApplicationController : IDisposable
{
    private readonly System.Windows.Application _application;
    private readonly AppSettingsService _settingsService = new();
    private readonly HardwareSensorReader _reader = new();
    private readonly NativeGpuControlService _gpuControlService = new();
    private readonly MainWindow _window;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly DispatcherTimer _refreshTimer;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private AppSettings _settings;
    private SettingsWindow? _settingsWindow;
    private bool _hasSnapshot;
    private bool _isExiting;
    private bool _heatwaveActive;
    private double? _lastHottestCelsius;
    private readonly WallpaperBridge _wallpaperBridge;
    private TemperatureSnapshot? _lastSnapshot;
    private bool _gpuBusy;
    private string? _gpuError;

    public TrayApplicationController(System.Windows.Application application)
    {
        _application = application;
        _settings = _settingsService.Load();
        _window = new MainWindow(_settings);
        _window.RefreshRequested += async (_, _) => await RefreshAsync();
        _window.HideRequested += (_, _) => _window.Hide();
        _window.SettingsRequested += (_, _) => ShowSettings();
        _window.HeatwaveRequested +=
            async (_, _) => await ToggleHeatwaveAsync();
        _window.ViewChanged += (_, _) => PersistCurrentView();
        _window.Closing += (_, eventArgs) =>
        {
            if (_isExiting)
            {
                return;
            }

            eventArgs.Cancel = true;
            _window.Hide();
        };

        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem("Vue complète");
        openItem.Click += (_, _) => ShowFullWindow();
        var dockItem = new Forms.ToolStripMenuItem("Vue dockée");
        dockItem.Click += (_, _) => ShowDockedWindow();
        var settingsItem = new Forms.ToolStripMenuItem("Paramètres");
        settingsItem.Click += (_, _) => ShowSettings();
        var refreshItem = new Forms.ToolStripMenuItem("Actualiser");
        refreshItem.Click += async (_, _) => await RefreshAsync();
        var exitItem = new Forms.ToolStripMenuItem("Quitter");
        exitItem.Click += (_, _) => Exit();
        menu.Items.AddRange([
            openItem,
            dockItem,
            settingsItem,
            refreshItem,
            new Forms.ToolStripSeparator(),
            exitItem
        ]);

        var initialIcon = TrayIconRenderer.Create(null, _settings.ThemeColorHex);
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = initialIcon,
            Visible = true,
            Text = "Conrad Sensor · initialisation",
            ContextMenuStrip = menu
        };
        _notifyIcon.MouseClick += (_, eventArgs) =>
        {
            if (eventArgs.Button == Forms.MouseButtons.Left)
            {
                ShowWindow();
            }
        };

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background);
        ApplyRefreshInterval();
        _refreshTimer.Tick += async (_, _) => await RefreshAsync();
        _wallpaperBridge = new WallpaperBridge(WallpaperBridge.LoadToken(),
            () => Task.Run(_gpuControlService.ReadState),
            command => _application.Dispatcher.InvokeAsync(
                () => HandleWallpaperCommandAsync(command)).Task.Unwrap());
    }

    public void Start()
    {
        if (_settings.StartWithWindows)
        {
            WindowsStartupRegistration.TrySetEnabled(true);
        }

        switch (_settings.StartupBehavior)
        {
            case StartupBehavior.Docked:
                ShowDockedWindow();
                break;
            case StartupBehavior.TrayOnly:
                break;
            case StartupBehavior.LastUsedView when _settings.LastView == WindowView.Docked:
                ShowDockedWindow();
                break;
            default:
                ShowFullWindow();
                break;
        }

        _refreshTimer.Start();
        _ = RefreshAsync();
        _ = StartWallpaperBridgeAsync();
    }

    private async Task StartWallpaperBridgeAsync()
    {
        try { await _wallpaperBridge.StartAsync(); }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            _notifyIcon.ShowBalloonTip(5000, "Conrad Sensor",
                "Connexion au fond indisponible : " + exception.Message, Forms.ToolTipIcon.Warning);
        }
    }

    private void PublishWallpaperState() => _wallpaperBridge.State =
        new(_lastSnapshot, _heatwaveActive, _gpuBusy, _gpuError);

    private async Task HandleWallpaperCommandAsync(WallpaperCommand command)
    {
        if (_isExiting) throw new InvalidOperationException("Conrad se ferme.");
        if (command.Action == "heatwave")
        {
            var enabled = command.Enabled!.Value;
            await ChangeGpuAsync(() => _gpuControlService.SetHeatwaveMode(enabled), enabled);
        }
        else
        {
            await ChangeGpuAsync(() => _gpuControlService.Apply(command.Settings!), false);
        }
    }

    private async Task<GpuControlState> ChangeGpuAsync(Func<GpuControlState> change, bool heatwave)
    {
        if (_gpuBusy) throw new InvalidOperationException("Un réglage GPU est déjà en cours.");
        _gpuBusy = true;
        _gpuError = null;
        _window.SetHeatwaveState(_heatwaveActive, busy: true);
        PublishWallpaperState();
        try
        {
            var state = await Task.Run(change);
            _heatwaveActive = heatwave;
            if (_settingsWindow?.IsVisible == true) _settingsWindow.ApplyGpuControlState(state);
            await RefreshAsync();
            return state;
        }
        catch (Exception exception)
        {
            _gpuError = exception.Message;
            throw;
        }
        finally
        {
            _gpuBusy = false;
            _window.SetHeatwaveState(_heatwaveActive);
            PublishWallpaperState();
        }
    }

    private async Task RefreshAsync()
    {
        if (!await _refreshGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            if (!_hasSnapshot)
            {
                _window.SetLoading();
            }

            _window.SetRefreshing(true);
            var snapshot = await Task.Run(_reader.Read);
            _lastSnapshot = snapshot;
            PublishWallpaperState();
            _window.Render(snapshot);
            UpdateTray(snapshot);
            _hasSnapshot = true;
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            _window.ShowError("Vérifie que MSI Center et ses services sont actifs.");
            _notifyIcon.Text = "Conrad Sensor · capteurs indisponibles";
            _lastSnapshot = null;
            PublishWallpaperState();
        }
        finally
        {
            _window.SetRefreshing(false);
            _refreshGate.Release();
        }
    }

    private void UpdateTray(TemperatureSnapshot snapshot)
    {
        _lastHottestCelsius = snapshot.HottestCelsius;
        var previousIcon = _notifyIcon.Icon;
        var nextIcon = TrayIconRenderer.Create(snapshot.HottestCelsius, _settings.ThemeColorHex);
        _notifyIcon.Icon = nextIcon;
        previousIcon?.Dispose();

        var cpu = SensorFormatting.Temperature(snapshot.CpuPackageCelsius);
        var gpu = SensorFormatting.Temperature(snapshot.GpuCelsius);
        _notifyIcon.Text = TruncateTooltip($"Conrad Sensor · CPU {cpu} · GPU {gpu}");
    }

    private void ShowFullWindow()
    {
        _window.SetDockedMode(false);
        ShowWindow();
    }

    private void ShowDockedWindow()
    {
        _window.SetDockedMode(true);
        ShowWindow();
    }

    private void ShowWindow()
    {
        if (!_window.IsVisible)
        {
            _window.Show();
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
        _window.Focus();
    }

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings);
            if (_window.IsVisible)
            {
                _settingsWindow.Owner = _window;
            }

            _settingsWindow.SettingsChanged += OnSettingsChanged;
            _settingsWindow.ResetSettingsRequested += (_, _) =>
                OnSettingsChanged(_settingsWindow, new AppSettings());
            _settingsWindow.GpuControlApplyRequested +=
                async (sender, request) =>
                    await ApplyGpuControlAsync(
                        (SettingsWindow)sender!,
                        request);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();
        _settingsWindow.Focus();
        _ = LoadGpuControlsAsync(_settingsWindow);
    }

    private async Task LoadGpuControlsAsync(SettingsWindow window)
    {
        window.SetGpuControlLoading();
        try
        {
            var state = await Task.Run(_gpuControlService.ReadState);
            if (_settingsWindow == window && window.IsVisible)
            {
                window.ApplyGpuControlState(state);
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            if (_settingsWindow == window && window.IsVisible)
            {
                window.ShowGpuControlError(
                    "Impossible de joindre le pilote NVIDIA.");
            }
        }
    }

    private async Task ApplyGpuControlAsync(
        SettingsWindow window,
        GpuControlRequest request)
    {
        try
        {
            var state = await ChangeGpuAsync(
                () => _gpuControlService.Apply(request), false);
            if (_settingsWindow == window && window.IsVisible)
            {
                window.ApplyGpuControlState(state);
            }
            _heatwaveActive = false;
            _window.SetHeatwaveState(active: false);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            if (_settingsWindow == window && window.IsVisible)
            {
                window.ShowGpuControlError(exception.Message);
            }
        }
    }

    private async Task ToggleHeatwaveAsync()
    {
        try
        {
            var requestedState = !_heatwaveActive;
            await ChangeGpuAsync(() => _gpuControlService.SetHeatwaveMode(requestedState), requestedState);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            _window.SetHeatwaveState(_heatwaveActive);
            _window.ShowHeatwaveError(exception.Message);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        settings = AppSettingsService.Normalize(settings);
        if (settings.StartWithWindows != _settings.StartWithWindows &&
            !WindowsStartupRegistration.TrySetEnabled(settings.StartWithWindows))
        {
            settings = settings with { StartWithWindows = _settings.StartWithWindows };
        }

        _settings = settings;
        _settingsService.Save(_settings);
        ApplyRefreshInterval();
        _window.ApplySettings(_settings);
        _settingsWindow?.ApplySettings(_settings);
        RefreshTrayColor();
    }

    private void PersistCurrentView()
    {
        var lastView = _window.IsDocked ? WindowView.Docked : WindowView.Full;
        if (_settings.LastView == lastView)
        {
            return;
        }

        _settings = _settings with { LastView = lastView };
        _settingsService.Save(_settings);
    }

    private void ApplyRefreshInterval() =>
        _refreshTimer.Interval = TimeSpan.FromSeconds(_settings.RefreshIntervalSeconds);

    private void RefreshTrayColor()
    {
        var previousIcon = _notifyIcon.Icon;
        _notifyIcon.Icon = TrayIconRenderer.Create(
            _lastHottestCelsius,
            _settings.ThemeColorHex);
        previousIcon?.Dispose();
    }

    private static string TruncateTooltip(string value) =>
        value.Length <= 63 ? value : value[..63];

    private void Exit()
    {
        _isExiting = true;
        _refreshTimer.Stop();
        _notifyIcon.Visible = false;
        _settingsWindow?.Close();
        _window.Close();
        _application.Shutdown();
    }

    public void Dispose()
    {
        _wallpaperBridge.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _refreshTimer.Stop();
        _notifyIcon.Visible = false;
        _notifyIcon.Icon?.Dispose();
        _notifyIcon.Dispose();
        _gpuControlService.Dispose();
        _reader.Dispose();
        _refreshGate.Dispose();
    }
}
