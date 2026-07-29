using System.Threading;
using System.Windows;

namespace ConradSensor;

internal static class App
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (ElevatedGpuControlHost.TryRunHelper(args, out var exitCode))
        {
            Environment.ExitCode = exitCode;
            return;
        }

        using var mutex = new Mutex(
            initiallyOwned: true,
            "Local\\ConradSensor",
            out var isFirstInstance);

        if (!isFirstInstance)
        {
            System.Windows.MessageBox.Show(
                "Conrad Sensor est déjà lancé dans la zone de notification.",
                "Conrad Sensor",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var application = new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };

        using var controller = new TrayApplicationController(application);
        controller.Start();
        application.Run();
    }
}
