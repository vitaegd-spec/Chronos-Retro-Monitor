using System.Runtime.InteropServices;

namespace Chronos;

internal static class Program
{
    public const string ExitSignalName = "Chronos.ExitSignal";

    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        // "Chronos.exe --exit" asks a running instance to close cleanly (restoring normal colours).
        if (args.Any(a => string.Equals(a, "--exit", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ExitSignalName);
                signal.Set();
            }
            catch { }
            return;
        }

        SetProcessDPIAware();
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, "Chronos.Monochrome.Display.Mask", out bool first);
        if (!first) { MessageBox.Show("Chronos is already running.", "Chronos"); return; }
        Application.Run(new ChronosContext());
    }
}
