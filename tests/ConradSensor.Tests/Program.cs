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
var lowGpuControlRequest = AfterburnerControlService.NormalizeRequest(
    new GpuControlRequest(
        FanManual: true,
        FanPercent: 0,
        ThermalLimitCelsius: 40),
    gpuControlState);
Check("fan control clamps to hardware minimum",
    lowGpuControlRequest.FanPercent == 38);
Check("thermal control clamps to VBIOS minimum",
    lowGpuControlRequest.ThermalLimitCelsius == 65);
var highGpuControlRequest = AfterburnerControlService.NormalizeRequest(
    new GpuControlRequest(
        FanManual: true,
        FanPercent: 150,
        ThermalLimitCelsius: 100),
    gpuControlState);
Check("fan control clamps to hardware maximum",
    highGpuControlRequest.FanPercent == 100);
Check("thermal control clamps to VBIOS maximum",
    highGpuControlRequest.ThermalLimitCelsius == 88);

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
        LastView = WindowView.Docked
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

if (args.Contains("--gpu-control", StringComparer.OrdinalIgnoreCase))
{
    var service = new AfterburnerControlService();
    var before = service.ReadState(startIfNeeded: true);
    Console.WriteLine(
        $"GPU CONTROL available={before.Available} " +
        $"fanSupported={before.FanControlSupported} " +
        $"fan={(before.FanAuto ? "AUTO" : $"{before.FanPercent}%")} " +
        $"fanRange={before.FanMinPercent}-{before.FanMaxPercent}% " +
        $"thermal={before.ThermalLimitCelsius}C " +
        $"thermalRange={before.ThermalMinCelsius}-{before.ThermalMaxCelsius}C");
    Check("Afterburner control available", before.Available);

    if (before.Available)
    {
        var after = service.Apply(new GpuControlRequest(
            FanManual: !before.FanAuto,
            FanPercent: before.FanPercent,
            ThermalLimitCelsius: before.ThermalLimitCelsius));
        Check("fan mode preserved after no-op apply",
            after.FanAuto == before.FanAuto);
        Check("fan target preserved after no-op apply",
            before.FanAuto || after.FanPercent == before.FanPercent);
        Check("thermal target preserved after no-op apply",
            after.ThermalLimitCelsius == before.ThermalLimitCelsius);
    }
}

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
