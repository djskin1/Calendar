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

            // SERVER INSTALLATION MODE

            if (e.Args.Length == 2 &&
                e.Args[0].Equals(
                    "--install-ooo-server",
                    StringComparison.OrdinalIgnoreCase))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;

                try
                {
                    OooServerTask.Install(e.Args[1]);

                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    WriteSyncLog(
                        $"Server installation failed: {ex.Message}");

                    Shutdown(1);
                }

                return;
            }

            bool automaticSync = e.Args.Contains(
                "--sync-ooo-auto",
                StringComparer.OrdinalIgnoreCase);

            bool manualSync = e.Args.Contains(
                "--sync-ooo",
                StringComparer.OrdinalIgnoreCase);


            // =================================================
            // NORMAL APPLICATION START
            // =================================================

            if (!automaticSync && !manualSync)
            {
                MainWindow =
                    new CompanyCalendar.MainWindow();

                MainWindow.Show();

                return;
            }


            // =================================================
            // BACKGROUND OOO SYNCHRONIZATION
            // =================================================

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

                if (argumentIndex < 0 ||
                    argumentIndex + 1 >= e.Args.Length ||
                    string.IsNullOrWhiteSpace(
                        e.Args[argumentIndex + 1]) ||
                    e.Args[argumentIndex + 1].StartsWith("--"))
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


                // =============================================
                // AUTOMATIC SYNCHRONIZATION
                // =============================================

                if (automaticSync)
                {
                    WriteSyncLog("Automatic synchronization service started.");

                    while (true)
                    {
                        try
                        {
                            await OutOfOfficeSyncService.RunScheduledAsync(
                                thumbprint,
                                WriteSyncLog);
                        }
                        catch (Exception ex)
                        {
                            WriteSyncLog(
                                $"Synchronization failed: {ex.GetType().Name}");
                        }

                        await Task.Delay(TimeSpan.FromSeconds(15));
                    }
                }

                // =============================================
                // MANUAL SYNCHRONIZATION
                // =============================================

                else
                {
                    WriteSyncLog(
                        "Starting synchronization.");

                    result =
                        await OutOfOfficeSyncService
                            .SyncAllAsync(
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

        internal static void WriteSyncLog(string message)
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