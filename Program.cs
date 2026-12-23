using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("UsagePeek")]
[assembly: AssemblyProduct("UsagePeek")]
[assembly: AssemblyVersion("4.2.1.0")]
[assembly: AssemblyFileVersion("4.2.1.0")]
[assembly: AssemblyInformationalVersion("4.2.1")]

namespace UsagePeek
{
    internal static class Program
    {
        private const string SingleInstanceMutexName =
            "Local\\UsagePeek.SingleInstance";
        private const string ActivationEventName =
            "Local\\UsagePeek.ActivateInstance";

        [STAThread]
        private static void Main(string[] args)
        {
            if (SourceQuotaStatusLine.TryRun(args) || SelfUpdateRunner.TryRun(args))
            {
                return;
            }

            bool startHidden = HasArgument(args, "--background");
            bool createdNew;
            using (EventWaitHandle activationEvent = new EventWaitHandle(
                false, EventResetMode.AutoReset, ActivationEventName))
            using (Mutex mutex = new Mutex(
                true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    activationEvent.Set();
                    return;
                }

                DiagnosticsSnapshot.WatchMemoryFailure(System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsagePeek"));
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                TrayApplicationContext context =
                    new TrayApplicationContext(startHidden, activationEvent);
                EventHandler confirmStartup = null;
                confirmStartup = delegate
                {
                    Application.Idle -= confirmStartup;
                    SelfUpdateRunner.ConfirmStartup(args);
                };
                Application.Idle += confirmStartup;
                try
                {
                    Application.Run(context);
                }
                finally
                {
                    Application.Idle -= confirmStartup;
                }
                GC.KeepAlive(mutex);
            }
        }

        private static bool HasArgument(string[] args, string wanted)
        {
            if (args == null)
            {
                return false;
            }

            foreach (string argument in args)
            {
                if (string.Equals(argument, wanted,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
