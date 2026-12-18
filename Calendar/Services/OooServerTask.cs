using System.IO;
using System.Security.Principal;
using System.Globalization;

namespace Calendar.Services
{
	public static class OooServerTask
	{
		private const string TaskName =
			"Central Calendar OOO Sync";

		public static void EnsureStarted()
		{
			string? thumbprint =
				OutOfOfficeSyncService
					.FindLocalCertificateThumbprint();

			// Clients never register a synchronization task.

			if (string.IsNullOrWhiteSpace(thumbprint))
			{
				return;
			}

#if DEBUG
            // Visual Studio uses the existing in-app timer.
            // Do not lock the Debug executable.
            return;
#else

			string executable = Path.Combine(
				AppContext.BaseDirectory,
				"Calendar.exe");

			if (!File.Exists(executable))
			{
				throw new FileNotFoundException(
					"Calendar.exe not found.",
					executable);
			}

			using WindowsIdentity identity =
				WindowsIdentity.GetCurrent();

			string account = identity.Name;

			Type schedulerType =
				Type.GetTypeFromProgID("Schedule.Service")
				?? throw new InvalidOperationException(
					"Windows Task Scheduler unavailable.");

			dynamic scheduler =
				Activator.CreateInstance(schedulerType)!;

			scheduler.Connect();

			dynamic folder =
				scheduler.GetFolder("\\");

			dynamic definition =
				scheduler.NewTask(0);

			definition.RegistrationInfo.Description =
				"Central Calendar automatic Out of Office synchronization";

			definition.Principal.UserId = account;

			definition.Principal.LogonType = 3;

			definition.Principal.RunLevel = 0;


			// TASK SETTINGS

			definition.Settings.Enabled = true;

			definition.Settings.StartWhenAvailable = true;

			definition.Settings.Hidden = true;

			definition.Settings.MultipleInstances = 2;

			definition.Settings.ExecutionTimeLimit = "PT0S";

			definition.Settings.DisallowStartIfOnBatteries = false;

			definition.Settings.StopIfGoingOnBatteries = false;


			// START AT WINDOWS LOGON

			dynamic logonTrigger =
				definition.Triggers.Create(9);

			logonTrigger.UserId = account;

			logonTrigger.Enabled = true;


			// RESTART AUTOMATICALLY IF REQUIRED

			dynamic timeTrigger =
				definition.Triggers.Create(1);

			timeTrigger.StartBoundary =
				DateTime.Now.AddMinutes(1).ToString(
					"yyyy-MM-ddTHH:mm:ss",
					CultureInfo.InvariantCulture);

			timeTrigger.Repetition.Interval = "PT1M";

			timeTrigger.Enabled = true;


			// START THE EXISTING CALENDAR EXECUTABLE

			dynamic action =
				definition.Actions.Create(0);

			action.Path = executable;

			action.Arguments =
				$"--sync-ooo-auto {thumbprint}";

			action.WorkingDirectory =
				AppContext.BaseDirectory;


			// REGISTER AND START

			dynamic task =
				folder.RegisterTaskDefinition(
					TaskName,
					definition,
					6,
					account,
					null,
					3,
					null);

			task.Run(null);

#endif
		}
	}
}