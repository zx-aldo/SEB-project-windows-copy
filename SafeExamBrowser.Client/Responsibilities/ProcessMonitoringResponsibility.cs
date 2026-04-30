using System;
using System.Diagnostics;
using System.Linq;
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
				var processes = Process.GetProcesses()
					.Select(p => { try { return p.ProcessName; } catch { return null; } })
					.Where(n => n != null)
					.OrderBy(n => n)
					.Distinct()
					.ToList();

				Logger.Info($"Running processes ({processes.Count}): {string.Join(", ", processes)}");
				var signed = new StringBuilder();
				var unsigned = new StringBuilder();

				foreach (var process in Process.GetProcesses())
				{
					string name;

					try
					{
						name = process.ProcessName;

						//Logger.Info($"Running processes name ({name})");
					}
					catch
					{
						//Logger.Info($"Running processes name fail");
						continue;
					}

					string path = null;

					try
					{
						path = process.MainModule?.FileName;
						//Logger.Info($"Running processes path ({path})");
					}
					catch
					{
						//Logger.Info($"Running processes path fail");
						// access denied for system/32-bit processes — still log them
					}

					int pid;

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

				Logger.Info($"Running processes 2 ({processes.Count}): {string.Join(", ", processes)}");

				Logger.Info($"Signed processes ({signed.Length} chars):");
				foreach (var line in signed.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
				{
					Logger.Info(line);
				}

				Logger.Info($"Unsigned processes ({unsigned.Length} chars):");
				foreach (var line in unsigned.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
				{
					Logger.Info(line);
				}
			}
			catch (Exception e)
			{
				Logger.Info($"Failed to enumerate processes: {e.Message}");
			}
		}
	}
}
