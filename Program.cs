using System;
using System.Linq;
using System.Windows.Forms;
namespace MuseDesktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Command-line switches that do their job and exit, with no window.
        if (AutoStart.TryRunCommand(args, out var exitCode) ||
            SetupChecks.TryRunCommand(args, out exitCode))
        {
            return exitCode;
        }

        ApplicationConfiguration.Initialize();
        var minimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(startHidden: minimized));
        return 0;
    }
}
