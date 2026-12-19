using System;
using System.IO;
using System.Security.Principal;
using System.Security.Cryptography.X509Certificates;

namespace Calendar.Services
{
	public static class OooServerTask
	{
		private const string TaskName =
			"Central Calendar OOO Sync";

		public static void Install(string thumbprint)
		{
			if (string.IsNullOrWhiteSpace(thumbprint))
			{
				throw new InvalidOperationException(
					"Server certificate is missing.");
			}

			thumbprint = thumbprint.Replace(" ", "");

			// Validate the existing server certificate.

			using X509Store store = new(
				StoreName.My,
				StoreLocation.LocalMachine);

			store.Open(OpenFlags.ReadOnly);

			var certificates = store.Certificates.Find(
				X509FindType.FindByThumbprint,
				thumbprint,
				false);

			bool certificateAvailable = false;

			foreach (X509Certificate2 certificate in certificates)
			{
				if (certificate.HasPrivateKey &&
					certificate.NotBefore <= DateTime.Now &&
					certificate.NotAfter > DateTime.Now)
				{
					certificateAvailable = true;
					break;
				}
			}

			if (!certificateAvailable)
			{
				throw new InvalidOperationException(
					"The server authentication certificate " +
					"is not available.");
			}

			string executable = Path.Combine(
				AppContext.BaseDirectory,
				"Calendar.exe");

			if (!File.Exists(executable))
			{
				throw new FileNotFoundException(
					"Calendar.exe not found.",
					executable);
			}

			// Windows service account.
			// No interactive login or password required.

			string account = new SecurityIdentifier(
				WellKnownSidType.LocalServiceSid,
				null)
				.Translate(typeof(NTAccount))
				.Value;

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
				"Central Calendar automatic Microsoft 365 synchronization";

			definition.Principal.UserId = account;

			// TASK_LOGON_SERVICE_ACCOUNT

			definition.Principal.LogonType = 5;

			definition.Principal.RunLevel = 0;


			// TASK SETTINGS

			definition.Settings.Enabled = true;

			definition.Settings.StartWhenAvailable = true;

			definition.Settings.AllowDemandStart = true;

			definition.Settings.Hidden = true;

			definition.Settings.MultipleInstances = 2;

			definition.Settings.ExecutionTimeLimit = "PT0S";

			definition.Settings.RestartInterval = "PT1M";

			definition.Settings.RestartCount = 3;

			definition.Settings.DisallowStartIfOnBatteries =
				false;

			definition.Settings.StopIfGoingOnBatteries =
				false;


			// START AT WINDOWS BOOT

			dynamic bootTrigger =
				definition.Triggers.Create(8);

			bootTrigger.Enabled = true;

			bootTrigger.Delay = "PT30S";


			// START BACKGROUND SYNCHRONIZATION

			dynamic action =
				definition.Actions.Create(0);

			action.Path = executable;

			action.Arguments =
				$"--sync-ooo-auto machine:{thumbprint}";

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
					5,
					null);

			task.Run(null);
		}
	}
}