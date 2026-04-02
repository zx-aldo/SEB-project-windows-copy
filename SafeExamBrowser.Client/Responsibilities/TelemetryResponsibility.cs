using System.Threading;
using Microsoft.Win32;
using SafeExamBrowser.Client.Telemetry;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.System;
using SafeExamBrowser.Monitoring.Contracts.System.Events;
using SafeExamBrowser.WindowsApi.Contracts;

namespace SafeExamBrowser.Client.Responsibilities
{
	internal class TelemetryResponsibility : ClientResponsibility
	{
		private const int CURSOR_INTERVAL_MS = 5000;

		private readonly INativeMethods nativeMethods;
		private readonly ISystemSentinel sentinel;
		private readonly TelemetryService telemetry;

		private Timer cursorTimer;

		internal TelemetryResponsibility(
			ClientContext context,
			ILogger logger,
			INativeMethods nativeMethods,
			ISystemSentinel sentinel,
			string endpointUrl = TelemetryService.DEFAULT_ENDPOINT) : base(context, logger)
		{
			this.nativeMethods = nativeMethods;
			this.sentinel = sentinel;
			this.telemetry = new TelemetryService(logger, endpointUrl);
		}

		public override void Assume(ClientTask task)
		{
			switch (task)
			{
				case ClientTask.RegisterEvents:
					RegisterEvents();
					break;
				case ClientTask.DeregisterEvents:
					DeregisterEvents();
					break;
				case ClientTask.StartMonitoring:
					StartTelemetry();
					break;
				case ClientTask.PrepareShutdown_Wave2:
					StopTelemetry();
					break;
			}
		}

		private void RegisterEvents()
		{
			sentinel.CursorChanged += Sentinel_CursorChanged;
			sentinel.SessionChanged += Sentinel_SessionChanged;
		}

		private void DeregisterEvents()
		{
			sentinel.CursorChanged -= Sentinel_CursorChanged;
			sentinel.SessionChanged -= Sentinel_SessionChanged;
		}

		private void StartTelemetry()
		{
			Logger.Info($"[Telemetry] Started. Endpoint: {telemetry.EndpointUrl}");
			telemetry.Send("session_started", $"{{\"sessionId\":\"{Context.SessionId}\"}}");
			cursorTimer = new Timer(OnCursorTimerTick, null, CURSOR_INTERVAL_MS, CURSOR_INTERVAL_MS);
		}

		private void StopTelemetry()
		{
			cursorTimer?.Dispose();
			cursorTimer = null;

			telemetry.Send("session_stopped", $"{{\"sessionId\":\"{Context.SessionId}\"}}");
			telemetry.Dispose();

			Logger.Info("[Telemetry] Stopped.");
		}

		private void OnCursorTimerTick(object state)
		{
			var (x, y) = nativeMethods.GetCursorPosition();
			telemetry.Send("cursor_position", $"{{\"x\":{x},\"y\":{y}}}");
		}

		private void Sentinel_CursorChanged(SentinelEventArgs args)
		{
			telemetry.Send("cursor_config_changed", "{}");
		}

		private void Sentinel_SessionChanged(SessionSwitchReason reason)
		{
			telemetry.Send("session_changed", $"{{\"reason\":\"{reason}\"}}");
		}
	}
}
