using ConradSensor;

var failures = new List<string>();

Check("temperature formatting", SensorFormatting.Temperature(72.4) == "72°");
Check("missing formatting", SensorFormatting.Temperature(null) == "—");
Check("cool assessment", Assess(cpu: 52, gpu: 61).Level == ThermalLevel.Cool);
Check("warm CPU assessment", Assess(cpu: 78, gpu: 61).Level == ThermalLevel.Warm);
Check("hot GPU assessment", Assess(cpu: 60, gpu: 85).Level == ThermalLevel.Hot);
Check("hottest temperature", Snapshot(cpu: 66, gpu: 73).HottestCelsius == 73);

var normalizedSettings = AppSettingsService.Normalize(new AppSettings
{
    RefreshIntervalSeconds = 99,
    DockCorner = (DockCorner)999
});
Check("settings interval fallback", normalizedSettings.RefreshIntervalSeconds == 2);
Check("settings corner fallback", normalizedSettings.DockCorner == DockCorner.TopRight);
Check("settings theme fallback", normalizedSettings.ThemeColorHex == AppSettings.DefaultThemeColorHex);
Check("settings theme normalization", AppSettingsService.Normalize(
    new AppSettings { ThemeColorHex = "#12abEF" }).ThemeColorHex == "#12ABEF");

var gpuControlState = new GpuControlState(
    Available: true,
    FanControlSupported: true,
    ThermalControlSupported: true,
    FanAuto: false,
    FanPercent: 60,
    FanMinPercent: 38,
    FanMaxPercent: 100,
    ThermalLimitCelsius: 75,
    ThermalMinCelsius: 65,
    ThermalMaxCelsius: 88,
    Status: "test");
var lowGpuControlRequest = NativeGpuControlService.NormalizeRequest(
    new GpuControlRequest(
        FanManual: true,
        FanPercent: 0,
        ThermalLimitCelsius: 40),
    gpuControlState);
Check("native fan control clamps to hardware minimum",
    lowGpuControlRequest.FanPercent == 38);
Check("native thermal control clamps to hardware minimum",
    lowGpuControlRequest.ThermalLimitCelsius == 65);
var highGpuControlRequest = NativeGpuControlService.NormalizeRequest(
    new GpuControlRequest(
        FanManual: true,
        FanPercent: 150,
        ThermalLimitCelsius: 100),
    gpuControlState);
Check("native fan control clamps to hardware maximum",
    highGpuControlRequest.FanPercent == 100);
Check("native thermal control clamps to hardware maximum",
    highGpuControlRequest.ThermalLimitCelsius == 88);

var heatwaveRequest =
    NativeGpuControlService.CreateHeatwaveRequest(gpuControlState);
Check("heatwave uses manual fan mode",
    heatwaveRequest.FanManual);
Check("heatwave uses maximum fan speed",
    heatwaveRequest.FanPercent == 100);
Check("heatwave uses minimum thermal target",
    heatwaveRequest.ThermalLimitCelsius == 65);

var settingsPath = Path.Combine(
    Path.GetTempPath(),
    $"ConradSensor.Tests.{Guid.NewGuid():N}.json");
try
{
    var settingsService = new AppSettingsService(settingsPath);
    var expectedSettings = new AppSettings
    {
        RefreshIntervalSeconds = 5,
        StartupBehavior = StartupBehavior.Docked,
        DockCorner = DockCorner.BottomLeft,
        DockedAlwaysOnTop = false,
        LastView = WindowView.Docked,
        ThemeColorHex = "#2F80ED"
    };
    settingsService.Save(expectedSettings);
    Check("settings persistence", settingsService.Load() == expectedSettings);
}
finally
{
    File.Delete(settingsPath);
}

if (args.Contains("--hardware", StringComparer.OrdinalIgnoreCase))
{
    using var reader = new HardwareSensorReader();
    var snapshot = reader.Read();
    Console.WriteLine(
        $"HARDWARE cpu={SensorFormatting.Temperature(snapshot.CpuPackageCelsius)} " +
        $"coreMax={SensorFormatting.Temperature(snapshot.CpuHottestCoreCelsius)} " +
        $"gpu={SensorFormatting.Temperature(snapshot.GpuCelsius)} " +
        $"cores={snapshot.CpuCores.Count} " +
        $"gpuLoad={SensorFormatting.Percent(snapshot.GpuLoadPercent)} " +
        $"fan={SensorFormatting.Percent(snapshot.GpuFanPercent)} " +
        $"power={SensorFormatting.Watts(snapshot.GpuPowerWatts)}");
    Check("actual GPU temperature", snapshot.GpuCelsius is > 0);
    Check("actual CPU temperature", snapshot.CpuPackageCelsius is > 0);
    Check("six CPU cores", snapshot.CpuCores.Count == 6);
}

if (args.Contains(
        "--gpu-control-read",
        StringComparer.OrdinalIgnoreCase))
{
    using var service = new NativeGpuControlService();
    var state = service.ReadState();
    Console.WriteLine(
        $"GPU CONTROL available={state.Available} " +
        $"fanSupported={state.FanControlSupported} " +
        $"fan={(state.FanAuto ? "AUTO" : $"{state.FanPercent}%")} " +
        $"fanRange={state.FanMinPercent}-{state.FanMaxPercent}% " +
        $"thermal={state.ThermalLimitCelsius}C " +
        $"thermalRange={state.ThermalMinCelsius}-{state.ThermalMaxCelsius}C");
    Check("native GPU control available", state.Available);
    Check("native fan control available", state.FanControlSupported);
    Check("native fan range valid",
        state.FanMinPercent <= state.FanPercent &&
        state.FanPercent <= state.FanMaxPercent);
    Check("native thermal control available",
        state.ThermalControlSupported);
    Check("native thermal range valid",
        state.ThermalMinCelsius <= state.ThermalLimitCelsius &&
        state.ThermalLimitCelsius <= state.ThermalMaxCelsius);
}

if (args.Contains(
        "--gpu-control-fan-smoke",
        StringComparer.OrdinalIgnoreCase))
{
    using var service = new NativeGpuControlService();
    var before = service.ReadState();
    double? measuredFanPercent = null;
    GpuControlState? applied = null;

    try
    {
        applied = service.Apply(new GpuControlRequest(
            FanManual: true,
            FanPercent: 100,
            ThermalLimitCelsius: before.ThermalLimitCelsius));
        Thread.Sleep(TimeSpan.FromSeconds(2));

        using var reader = new HardwareSensorReader();
        measuredFanPercent = reader.Read().GpuFanPercent;
        Console.WriteLine(
            $"FAN SMOKE requested=100% " +
            $"reported={measuredFanPercent:0}%");
    }
    finally
    {
        _ = service.Apply(new GpuControlRequest(
            FanManual: false,
            FanPercent: before.FanPercent,
            ThermalLimitCelsius: before.ThermalLimitCelsius));
    }

    var restored = service.ReadState();
    Check("native fan entered manual mode",
        applied?.FanAuto == false);
    Check("native fan accepted 100 percent",
        applied?.FanPercent == 100);
    Check("physical fan reacted to manual target",
        measuredFanPercent is >= 90);
    Check("native fan restored to auto",
        restored.FanAuto);
}

if (args.Contains(
        "--gpu-control-thermal-smoke",
        StringComparer.OrdinalIgnoreCase))
{
    using var service = new NativeGpuControlService();
    var before = service.ReadState();
    var testTarget = before.ThermalLimitCelsius >
                     before.ThermalMinCelsius
        ? before.ThermalLimitCelsius - 1
        : before.ThermalLimitCelsius + 1;
    GpuControlState? applied = null;

    try
    {
        applied = service.Apply(new GpuControlRequest(
            FanManual: !before.FanAuto,
            FanPercent: before.FanPercent,
            ThermalLimitCelsius: testTarget));
        Console.WriteLine(
            $"THERMAL SMOKE requested={testTarget}C " +
            $"reported={applied.ThermalLimitCelsius}C");
    }
    finally
    {
        _ = service.Apply(new GpuControlRequest(
            FanManual: !before.FanAuto,
            FanPercent: before.FanPercent,
            ThermalLimitCelsius: before.ThermalLimitCelsius));
    }

    var restored = service.ReadState();
    Check("native thermal target changed",
        applied?.ThermalLimitCelsius == testTarget);
    Check("native thermal target restored",
        restored.ThermalLimitCelsius ==
        before.ThermalLimitCelsius);
}

if (args.Contains(
        "--gpu-control-heatwave-smoke",
        StringComparer.OrdinalIgnoreCase))
{
    using var service = new NativeGpuControlService();
    var before = service.ReadState();
    GpuControlState? active = null;
    double? measuredFanPercent = null;

    try
    {
        active = service.SetHeatwaveMode(enabled: true);
        Thread.Sleep(TimeSpan.FromSeconds(2));

        using var reader = new HardwareSensorReader();
        measuredFanPercent = reader.Read().GpuFanPercent;
        Console.WriteLine(
            $"HEATWAVE fan={measuredFanPercent:0}% " +
            $"thermal={active.ThermalLimitCelsius}C");
    }
    finally
    {
        _ = service.SetHeatwaveMode(enabled: false);
    }

    var restored = service.ReadState();
    Check("heatwave fan reached hardware maximum",
        active?.FanPercent == before.FanMaxPercent &&
        measuredFanPercent is >= 90);
    Check("heatwave thermal target reached hardware minimum",
        active?.ThermalLimitCelsius ==
        before.ThermalMinCelsius);
    Check("heatwave restored fan mode",
        restored.FanAuto == before.FanAuto);
    Check("heatwave restored thermal target",
        restored.ThermalLimitCelsius ==
        before.ThermalLimitCelsius);
}

await WallpaperBridgeChecks.Run(Check);

if (failures.Count > 0)
{
    Console.Error.WriteLine($"{failures.Count} test(s) failed: {string.Join(", ", failures)}");
    return 1;
}

Console.WriteLine("All Conrad Sensor checks passed.");
return 0;

void Check(string name, bool condition)
{
    if (condition)
    {
        Console.WriteLine($"PASS {name}");
    }
    else
    {
        Console.WriteLine($"FAIL {name}");
        failures.Add(name);
    }
}

static ThermalAssessment Assess(double cpu, double gpu) =>
    ThermalAssessment.From(Snapshot(cpu, gpu));

static TemperatureSnapshot Snapshot(double cpu, double gpu) =>
    new(
        CpuPackageCelsius: cpu,
        CpuHottestCoreCelsius: cpu - 1,
        CpuCores: [],
        CpuLoadPercent: 10,
        GpuCelsius: gpu,
        GpuLoadPercent: 20,
        GpuFanPercent: 30,
        GpuPowerWatts: 100,
        FetchedAt: DateTimeOffset.Now);
