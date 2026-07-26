using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ConradSensor;

internal sealed record GpuControlState(
    bool Available,
    bool FanControlSupported,
    bool ThermalControlSupported,
    bool FanAuto,
    int FanPercent,
    int FanMinPercent,
    int FanMaxPercent,
    int ThermalLimitCelsius,
    int ThermalMinCelsius,
    int ThermalMaxCelsius,
    string Status)
{
    public static GpuControlState Unavailable(string status) =>
        new(
            Available: false,
            FanControlSupported: false,
            ThermalControlSupported: false,
            FanAuto: true,
            FanPercent: 0,
            FanMinPercent: 0,
            FanMaxPercent: 100,
            ThermalLimitCelsius: 0,
            ThermalMinCelsius: 0,
            ThermalMaxCelsius: 100,
            Status: status);
}

internal sealed record GpuControlRequest(
    bool FanManual,
    int FanPercent,
    int ThermalLimitCelsius);

internal sealed class AfterburnerControlService
{
    private const string MappingName = "MACMSharedMemory";
    private const string MutexName = @"Global\Access_MACMSharedMemory";
    private const string AfterburnerPath =
        @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe";

    private const uint FileMapWrite = 0x0002;
    private const uint FileMapRead = 0x0004;
    private const uint ExpectedSignature = 0x4D41434D;
    private const uint FanControlFlag = 0x00000008;
    private const uint ThermalControlFlag = 0x00002000;
    private const int FanAutoFlag = 0x00000001;
    private const int FlushCommand = 0x00AB0001;
    private const int CommandOffset = 32;

    public GpuControlState ReadState(bool startIfNeeded)
    {
        try
        {
            using var mapping = OpenMapping(FileMapRead, startIfNeeded);
            if (mapping is null)
            {
                return GpuControlState.Unavailable(
                    File.Exists(AfterburnerPath)
                        ? "MSI Afterburner n’est pas actif."
                        : "MSI Afterburner n’est pas installé.");
            }

            using var view = mapping.Map(FileMapRead);
            return ReadState(view.Address);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or UnauthorizedAccessException)
        {
            return GpuControlState.Unavailable(exception.Message);
        }
    }

    public GpuControlState Apply(GpuControlRequest request)
    {
        using var mapping = OpenMapping(FileMapRead | FileMapWrite, startIfNeeded: true)
            ?? throw new InvalidOperationException(
                "Impossible de démarrer l’interface de contrôle MSI Afterburner.");
        using var view = mapping.Map(FileMapRead | FileMapWrite);
        using var mutex = new Mutex(initiallyOwned: false, MutexName);

        var hasMutex = false;
        try
        {
            try
            {
                hasMutex = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                hasMutex = true;
            }

            if (!hasMutex)
            {
                throw new InvalidOperationException(
                    "MSI Afterburner n’a pas libéré son verrou de contrôle.");
            }

            var state = ReadState(view.Address);
            if (!state.Available)
            {
                throw new InvalidOperationException(state.Status);
            }

            var normalizedRequest = NormalizeRequest(request, state);
            var entry = GetMasterGpuEntry(view.Address);
            if (state.FanControlSupported)
            {
                var fanFlags = Marshal.ReadInt32(entry, 56);
                if (normalizedRequest.FanManual)
                {
                    Marshal.WriteInt32(entry, 52, normalizedRequest.FanPercent);
                    Marshal.WriteInt32(entry, 56, fanFlags & ~FanAutoFlag);
                }
                else
                {
                    Marshal.WriteInt32(entry, 56, fanFlags | FanAutoFlag);
                }
            }

            if (state.ThermalControlSupported)
            {
                Marshal.WriteInt32(
                    entry, 220, normalizedRequest.ThermalLimitCelsius);
            }

            Marshal.WriteInt32(view.Address, CommandOffset, FlushCommand);
        }
        finally
        {
            if (hasMutex)
            {
                mutex.ReleaseMutex();
            }
        }

        NotifyAfterburner();
        WaitForCommandCompletion(view.Address);
        return ReadState(view.Address);
    }

    internal static GpuControlRequest NormalizeRequest(
        GpuControlRequest request,
        GpuControlState state) =>
        request with
        {
            FanPercent = state.FanControlSupported
                ? Math.Clamp(
                    request.FanPercent,
                    state.FanMinPercent,
                    state.FanMaxPercent)
                : request.FanPercent,
            ThermalLimitCelsius = state.ThermalControlSupported
                ? Math.Clamp(
                    request.ThermalLimitCelsius,
                    state.ThermalMinCelsius,
                    state.ThermalMaxCelsius)
                : request.ThermalLimitCelsius
        };

    private static GpuControlState ReadState(IntPtr address)
    {
        var entry = GetMasterGpuEntry(address);
        var flags = unchecked((uint)Marshal.ReadInt32(entry, 0));
        var fanSupported = (flags & FanControlFlag) != 0;
        var thermalSupported = (flags & ThermalControlFlag) != 0;
        var fanFlags = Marshal.ReadInt32(entry, 56);

        return new GpuControlState(
            Available: true,
            FanControlSupported: fanSupported,
            ThermalControlSupported: thermalSupported,
            FanAuto: (fanFlags & FanAutoFlag) != 0,
            FanPercent: fanSupported ? Marshal.ReadInt32(entry, 52) : 0,
            FanMinPercent: fanSupported ? Marshal.ReadInt32(entry, 60) : 0,
            FanMaxPercent: fanSupported ? Marshal.ReadInt32(entry, 64) : 100,
            ThermalLimitCelsius: thermalSupported ? Marshal.ReadInt32(entry, 220) : 0,
            ThermalMinCelsius: thermalSupported ? Marshal.ReadInt32(entry, 224) : 0,
            ThermalMaxCelsius: thermalSupported ? Marshal.ReadInt32(entry, 228) : 100,
            Status: "MSI Afterburner actif · RTX 2060 SUPER");
    }

    private static IntPtr GetMasterGpuEntry(IntPtr address)
    {
        var signature = unchecked((uint)Marshal.ReadInt32(address, 0));
        var version = unchecked((uint)Marshal.ReadInt32(address, 4));
        var headerSize = Marshal.ReadInt32(address, 8);
        var gpuCount = Marshal.ReadInt32(address, 12);
        var entrySize = Marshal.ReadInt32(address, 16);
        var masterGpu = Marshal.ReadInt32(address, 20);

        if (signature != ExpectedSignature ||
            version < 0x00020001 ||
            headerSize < 36 ||
            entrySize < 244 ||
            gpuCount <= 0 ||
            masterGpu < 0 ||
            masterGpu >= gpuCount)
        {
            throw new InvalidOperationException(
                "Interface de contrôle MSI Afterburner incompatible.");
        }

        return IntPtr.Add(address, checked(headerSize + (masterGpu * entrySize)));
    }

    private static NativeMapping? OpenMapping(uint access, bool startIfNeeded)
    {
        var handle = NativeMethods.OpenFileMapping(access, false, MappingName);
        if (handle != IntPtr.Zero)
        {
            return new NativeMapping(handle);
        }

        if (!startIfNeeded || !File.Exists(AfterburnerPath))
        {
            return null;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = AfterburnerPath,
            Arguments = "-m",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Minimized
        });

        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
            handle = NativeMethods.OpenFileMapping(access, false, MappingName);
            if (handle != IntPtr.Zero)
            {
                return new NativeMapping(handle);
            }
        }

        return null;
    }

    private static void NotifyAfterburner()
    {
        var message = NativeMethods.RegisterWindowMessage("MACMCmdNotification");
        var window = NativeMethods.FindWindow(null, "MSI Afterburner ");
        if (window == IntPtr.Zero)
        {
            window = Process.GetProcessesByName("MSIAfterburner")
                .Select(process => process.MainWindowHandle)
                .FirstOrDefault(handle => handle != IntPtr.Zero);
        }

        if (window != IntPtr.Zero)
        {
            NativeMethods.PostMessage(window, message, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static void WaitForCommandCompletion(IntPtr address)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (Marshal.ReadInt32(address, CommandOffset) == 0)
            {
                return;
            }

            Thread.Sleep(100);
        }

        throw new InvalidOperationException(
            "MSI Afterburner n’a pas confirmé l’application des réglages.");
    }

    private sealed class NativeMapping(IntPtr handle) : IDisposable
    {
        private IntPtr _handle = handle;

        public NativeView Map(uint access)
        {
            var address = NativeMethods.MapViewOfFile(
                _handle,
                access,
                0,
                0,
                UIntPtr.Zero);
            if (address == IntPtr.Zero)
            {
                throw new UnauthorizedAccessException(
                    "Impossible d’ouvrir la mémoire de contrôle MSI Afterburner.");
            }

            return new NativeView(address);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }

    private sealed class NativeView(IntPtr address) : IDisposable
    {
        public IntPtr Address { get; } = address;

        public void Dispose() => NativeMethods.UnmapViewOfFile(Address);
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", EntryPoint = "OpenFileMappingW", SetLastError = true)]
        public static extern IntPtr OpenFileMapping(
            uint desiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
            [MarshalAs(UnmanagedType.LPWStr)] string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr MapViewOfFile(
            IntPtr fileMapping,
            uint desiredAccess,
            uint fileOffsetHigh,
            uint fileOffsetLow,
            UIntPtr numberOfBytesToMap);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnmapViewOfFile(IntPtr baseAddress);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW")]
        public static extern uint RegisterWindowMessage(
            [MarshalAs(UnmanagedType.LPWStr)] string value);

        [DllImport("user32.dll", EntryPoint = "FindWindowW")]
        public static extern IntPtr FindWindow(
            [MarshalAs(UnmanagedType.LPWStr)] string? className,
            [MarshalAs(UnmanagedType.LPWStr)] string windowName);

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(
            IntPtr window,
            uint message,
            IntPtr wParam,
            IntPtr lParam);
    }
}
