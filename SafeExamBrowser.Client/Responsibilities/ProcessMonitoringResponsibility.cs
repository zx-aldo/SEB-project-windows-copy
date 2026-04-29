using System;
using System.Diagnostics;
using System.Linq;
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
			}
			catch (Exception e)
			{
				Logger.Warn($"Failed to enumerate processes: {e.Message}");
			}
		}
	}
}
