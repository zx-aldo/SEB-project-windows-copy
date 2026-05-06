using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using SafeExamBrowser.Logging.Contracts;

namespace SafeExamBrowser.Client.Responsibilities
{
	internal class ProcessMonitoringResponsibility : ClientResponsibility
	{
		private const int INTERVAL_MS = 30000;

		private Timer timer;

		public ProcessMonitoringResponsibility(ClientContext context, ILogger logger) : base(context, logger)
		{
		}

		public override void Assume(ClientTask task)
		{
			switch (task)
			{
				case ClientTask.StartMonitoring:
					Start();
					break;
				case ClientTask.PrepareShutdown_Wave2:
					Stop();
					break;
			}
		}

		private void Start()
		{
			Logger.Info("Starting process monitoring.");
			timer = new Timer(OnTick, null, 0, INTERVAL_MS);
		}

		private void Stop()
		{
			timer?.Dispose();
			timer = null;
			Logger.Info("Stopped process monitoring.");
		}

		private void OnTick(object state)
		{
			try
			{
				var signed = new StringBuilder();
				var unsigned = new StringBuilder();

				foreach (var process in Process.GetProcesses())
				{
					string name;
					string path = null;
					int pid;

					try
					{
						name = process.ProcessName;
					}
					catch
					{
						continue;
					}

					try
					{
						path = process.MainModule?.FileName;
					}
					catch
					{
						// access denied for system/32-bit processes — still log them
					}

					try
					{
						pid = process.Id;
					}
					catch
					{
						pid = -1;
					}

					if (!string.IsNullOrEmpty(path) && File.Exists(path))
					{
						try
						{
							using (var cert = new X509Certificate2(path))
							{
								signed.AppendLine($"  {name} (PID {pid}): {cert.SubjectName.Name}");
								continue;
							}
						}
						catch
						{
						}
					}

					unsigned.AppendLine($"  {name} (PID {pid})");
				}

				Logger.Info($"Signed processes:\n{signed}");
				Logger.Info($"Unsigned processes:\n{unsigned}");
			}
			catch (Exception e)
			{
				Logger.Warn($"Failed to enumerate processes: {e.Message}");
			}
		}
	}
}
