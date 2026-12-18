using Calendar.Services;
using System.IO;
using System.Windows;

namespace Calendar
{
    public partial class App : Application
    {
        protected override async void OnStartup(
            StartupEventArgs e)
        {
            base.OnStartup(e);

            // =============================================
            // NORMAL APPLICATION START
            // =============================================

            bool automaticSync = e.Args.Contains(
                "--sync-ooo-auto",
                StringComparer.OrdinalIgnoreCase);

            if (!automaticSync &&
                !e.Args.Contains(
                    "--sync-ooo",
                    StringComparer.OrdinalIgnoreCase))


                // =============================================
                // BACKGROUND OOO SYNCHRONIZATION
                // =============================================

                ShutdownMode =
                ShutdownMode.OnExplicitShutdown;

            try
            {
                int argumentIndex =
                    Array.FindIndex(
                        e.Args,
                        argument => string.Equals(
                            argument,
                            automaticSync
                            ? "--sync-ooo-auto"
                            : "--sync-ooo",
                        StringComparison.OrdinalIgnoreCase));

                if (argumentIndex + 1 >= e.Args.Length)
                {
                    throw new InvalidOperationException(
                        "Certificate thumbprint is missing.");
                }

                string thumbprint =
                    e.Args[argumentIndex + 1];

                bool shareNotes =
                    e.Args.Contains(
                        "--share-notes",
                        StringComparer.OrdinalIgnoreCase);

                int result;

                if (automaticSync)
                {
                    result =
                        await OutOfOfficeSyncService.RunScheduledAsync(
                            thumbprint,
                            WriteSyncLog);
                }
                else
                {
                    WriteSyncLog("Starting synchronization.");

                    result =
                        await OutOfOfficeSyncService.SyncAllAsync(
                            thumbprint,
                            shareNotes,
                            WriteSyncLog);
                }

                Shutdown(result);
            }
            catch (Exception ex)
            {
                try
                {
                    WriteSyncLog(
                        $"Synchronization failed: {ex.GetType().Name}");
                }
                finally
                {
                    Shutdown(1);
                }
            }
        }


        // =====================================================
        // SYNCHRONIZATION LOG
        // =====================================================

        private static void WriteSyncLog(string message)
        {
            string directory =
                Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),

                    "CentralCalendar",
                    "Logs");

            Directory.CreateDirectory(directory);

            string logFile =
                Path.Combine(
                    directory,
                    "OutOfOfficeSync.log");

            File.AppendAllText(
                logFile,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} " +
                message +
                Environment.NewLine);
        }
    }
}