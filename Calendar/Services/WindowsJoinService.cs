using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Calendar.Services
{
	public enum WindowsJoinType
	{
		Unknown,
		Workgroup,
		DomainJoined,
		EntraJoined,
		HybridJoined
	}

	public sealed class WindowsJoinInformation
	{
		public WindowsJoinType JoinType { get; init; }

		public bool DomainJoined { get; init; }

		public bool EntraJoined { get; init; }

		public bool AzureAdPrt { get; init; }

		public string DomainName { get; init; } = "";

		public string TenantId { get; init; } = "";

		public string TenantName { get; init; } = "";
	}

	public static class WindowsJoinService
	{
		public static async Task<WindowsJoinInformation>
			GetJoinInformationAsync()
		{
			try
			{
				string executable = Path.Combine(
					Environment.SystemDirectory,
					"dsregcmd.exe");

				using Process process = new()
				{
					StartInfo = new ProcessStartInfo
					{
						FileName = executable,
						Arguments = "/status",
						UseShellExecute = false,
						RedirectStandardOutput = true,
						RedirectStandardError = true,
						CreateNoWindow = true
					}
				};

				if (!process.Start())
				{
					return new WindowsJoinInformation();
				}

				Task<string> outputTask =
					process.StandardOutput.ReadToEndAsync();

				Task<string> errorTask =
					process.StandardError.ReadToEndAsync();

				using CancellationTokenSource timeout =
					new(TimeSpan.FromSeconds(10));

				try
				{
					await process.WaitForExitAsync(
						timeout.Token);
				}
				catch (OperationCanceledException)
				{
					if (!process.HasExited)
					{
						process.Kill(
							entireProcessTree: true);
					}

					return new WindowsJoinInformation();
				}

				string output = await outputTask;

				await errorTask;

				if (process.ExitCode != 0)
				{
					return new WindowsJoinInformation();
				}

				string domainJoinedValue =
					ReadValue(output, "DomainJoined");

				string entraJoinedValue =
					ReadValue(output, "AzureAdJoined");

				if (string.IsNullOrWhiteSpace(
						domainJoinedValue) ||
					string.IsNullOrWhiteSpace(
						entraJoinedValue))
				{
					return new WindowsJoinInformation();
				}

				bool domainJoined =
					IsYes(domainJoinedValue);

				bool entraJoined =
					IsYes(entraJoinedValue);

				WindowsJoinType joinType =
					(domainJoined, entraJoined) switch
					{
						(true, true) =>
							WindowsJoinType.HybridJoined,

						(true, false) =>
							WindowsJoinType.DomainJoined,

						(false, true) =>
							WindowsJoinType.EntraJoined,

						_ =>
							WindowsJoinType.Workgroup
					};

				return new WindowsJoinInformation
				{
					JoinType = joinType,

					DomainJoined = domainJoined,

					EntraJoined = entraJoined,

					AzureAdPrt = IsYes(
						ReadValue(output, "AzureAdPrt")),

					DomainName =
						ReadValue(output, "DomainName"),

					TenantId =
						ReadValue(output, "TenantId"),

					TenantName =
						ReadValue(output, "TenantName")
				};
			}
			catch (Exception ex)
			{
				Debug.WriteLine(
					$"Windows join detection: {ex.Message}");

				return new WindowsJoinInformation();
			}
		}

		private static bool IsYes(string value)
		{
			return value.Equals(
				"YES",
				StringComparison.OrdinalIgnoreCase);
		}

		private static string ReadValue(
			string output,
			string key)
		{
			Match match = Regex.Match(
				output,
				$@"^\s*{Regex.Escape(key)}\s*:\s*([^\r\n]*)",
				RegexOptions.Multiline |
				RegexOptions.IgnoreCase);

			return match.Success
				? match.Groups[1].Value.Trim()
				: "";
		}
	}
}