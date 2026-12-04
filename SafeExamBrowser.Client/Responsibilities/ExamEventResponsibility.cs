/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using SafeExamBrowser.Client.ExamEvents;
using SafeExamBrowser.Client.Telemetry;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Applications;
using SafeExamBrowser.Settings.Security;
using SafeExamBrowser.SystemComponents.Contracts;
using SafeExamBrowser.SystemComponents.Contracts.Network;
using SafeExamBrowser.SystemComponents.Peripherals;
using SafeExamBrowser.WindowsApi.Contracts;

namespace SafeExamBrowser.Client.Responsibilities
{
	internal sealed class ExamEventResponsibility : ClientResponsibility
	{
		private readonly ApplicationMonitor applicationMonitor;
		private readonly INativeMethods nativeMethods;
		private readonly INetworkAdapter networkAdapter;
		private readonly IUserInfo userInfo;
		private readonly PeripheralMonitor peripheralMonitor = new PeripheralMonitor();
		private readonly object queueLock = new object();
		private readonly Dictionary<string, string> connectedDevices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		private BlockingCollection<Action> queue;
		private Stopwatch clock;
		private Thread writerThread;
		private Timer timer;
		private Guid? observationHook;
		private ExamEventLog log;
		private ExamEventDelivery delivery;
		private string requiredWebcamId;
		private string pseudonymSalt;
		private uint clientProcessId;
		private long lastScan;
		private bool seeded;
		private int scanRequested;
		private int tickQueued;

		internal ExamEventResponsibility(ClientContext context, ILogger logger, ApplicationMonitor applicationMonitor,
			INativeMethods nativeMethods, INetworkAdapter networkAdapter, IUserInfo userInfo) : base(context, logger)
		{
			this.applicationMonitor = applicationMonitor;
			this.nativeMethods = nativeMethods;
			this.networkAdapter = networkAdapter;
			this.userInfo = userInfo;
		}

		public override void Assume(ClientTask task)
		{
			switch (task)
			{
				case ClientTask.StartExamEventLogging:
					Start();
					break;
				case ClientTask.StopExamEventLogging:
					Stop();
					break;
			}
		}

		internal void RecordShortcut(string shortcut, string operation)
		{
			Post(now => log.ShortcutAttempted(shortcut, operation, now));
		}

		private void Start()
		{
			if (writerThread != null)
			{
				return;
			}

			TelemetryService telemetry = null;
			BlockingCollection<Action> pending = null;

			try
			{
				var fallbackPath = Path.ChangeExtension(Context.AppConfig.ClientLogFilePath, $"{Context.SessionId:N}.unsent.events.jsonl");
				var sessionId = Context.SessionId.ToString("D");
				pseudonymSalt = Guid.NewGuid().ToString("N");
				var userId = Context.HashAlgorithm.GenerateHashFor($"{pseudonymSalt}:user:{userInfo.GetUserSid()}");

				using (var process = Process.GetCurrentProcess())
				{
					clientProcessId = (uint) process.Id;
				}

				requiredWebcamId = Environment.GetEnvironmentVariable("SEB_EXAM_REQUIRED_WEBCAM_PNP_ID")?.Trim();
				telemetry = new TelemetryService(Logger) { CustomUserID = Settings.CustomUserID ?? string.Empty };
				var telemetrySessionId = Settings.Browser.ConfigurationKey;
				delivery = new ExamEventDelivery(telemetry, string.IsNullOrEmpty(telemetrySessionId) ? sessionId : telemetrySessionId, fallbackPath, Logger);
				clock = Stopwatch.StartNew();
				log = new ExamEventLog(delivery.Enqueue, sessionId, userId, DateTime.UtcNow);
				pending = new BlockingCollection<Action>();
				writerThread = new Thread(() => WriteEvents(pending)) { IsBackground = true, Name = "SEB exam event writer" };
				writerThread.Start();

				lock (queueLock)
				{
					queue = pending;
				}
			}
			catch (Exception e)
			{
				if (delivery != null)
				{
					delivery.Dispose();
					delivery = null;
				}
				else
				{
					telemetry?.Dispose();
				}

				pending?.Dispose();
				writerThread = null;
				Logger.Error("Failed to start the exam event log.", e);
				return;
			}

			try
			{
				lock (queueLock)
				{
					networkAdapter.AvailabilityChanged += Network_AvailabilityChanged;
					Network_AvailabilityChanged(networkAdapter.IsAvailable);
				}
			}
			catch (Exception e)
			{
				Logger.Error("Failed to read the initial network availability for the exam event log.", e);
			}

			try
			{
				lock (queueLock)
				{
					if (Settings.Security.KioskMode == KioskMode.None)
					{
						// Application enforcement is inactive in this mode. Use the same native foreground observer without enabling enforcement.
						observationHook = nativeMethods.RegisterSystemForegroundEvent(Window_ForegroundChanged);
					}
					else
					{
						applicationMonitor.ForegroundChanged += Window_ForegroundChanged;
					}

					Window_ForegroundChanged(nativeMethods.GetForegroundWindow());
				}
			}
			catch (Exception e)
			{
				Logger.Error("Failed to initialize foreground observations for the exam event log.", e);
			}

			timer = new Timer(Tick, null, 0, 500);
			Logger.Info($"Sending structured exam events to '{TelemetryService.DEFAULT_ENDPOINT}'.");
		}

		private void Stop()
		{
			BlockingCollection<Action> pending;

			lock (queueLock)
			{
				pending = queue;
				queue = null;
			}

			if (pending == null)
			{
				return;
			}

			networkAdapter.AvailabilityChanged -= Network_AvailabilityChanged;
			applicationMonitor.ForegroundChanged -= Window_ForegroundChanged;
			timer?.Dispose();

			if (observationHook.HasValue)
			{
				try
				{
					nativeMethods.DeregisterSystemEventHook(observationHook.Value);
				}
				catch (Exception e)
				{
					Logger.Error("Failed to deregister the exam event foreground hook.", e);
				}

				observationHook = null;
			}

			pending.CompleteAdding();
			writerThread.Join();
			writerThread = null;
			pending.Dispose();
			delivery.Dispose();
			delivery = null;
		}

		private bool Post(Action<long> action)
		{
			lock (queueLock)
			{
				if (queue == null)
				{
					return false;
				}

				var now = clock.ElapsedMilliseconds;
				queue.Add(() => action(now));
				return true;
			}
		}

		private void Network_AvailabilityChanged(bool available)
		{
			Post(now => log.ConnectivityChanged(available, now));
		}

		private void Window_ForegroundChanged(IntPtr window)
		{
			if (window != IntPtr.Zero)
			{
				var processId = nativeMethods.GetProcessIdFor(window);

				if (processId != 0)
				{
					var focused = processId == clientProcessId;
					Post(now => log.FocusChanged(focused, now));
				}
			}
		}

		private void Tick(object state)
		{
			if (Interlocked.Exchange(ref tickQueued, 1) != 0)
			{
				return;
			}

			if (!Post(now =>
			{
				try
				{
					var requested = Interlocked.Exchange(ref scanRequested, 0) != 0;

					if (requested || now - lastScan >= 3000)
					{
						lastScan = now;

						try
						{
							UpdateDevices(now);
						}
						catch (Exception e)
						{
							Logger.Error("Failed to refresh the exam event device inventory.", e);
						}
					}

					log.CheckThresholds(now);
				}
				finally
				{
					Interlocked.Exchange(ref tickQueued, 0);
				}
			}))
			{
				Interlocked.Exchange(ref tickQueued, 0);
			}
		}

		private void WriteEvents(BlockingCollection<Action> pending)
		{
			try
			{
				using (peripheralMonitor)
				{
					connectedDevices.Clear();
					seeded = false;
					lastScan = 0;
					Interlocked.Exchange(ref scanRequested, 1);
					peripheralMonitor.Changed += Peripheral_Changed;

					try
					{
						peripheralMonitor.Start();
					}
					catch (Exception e)
					{
						Logger.Error("Failed to subscribe to WMI device changes. Periodic inventory checks will continue.", e);
					}

					foreach (var sample in pending.GetConsumingEnumerable())
					{
						try
						{
							sample();
						}
						catch (Exception e)
						{
							Logger.Error("Failed to process an exam event observation.", e);
						}
					}

					peripheralMonitor.Changed -= Peripheral_Changed;
				}
			}
			catch (Exception e)
			{
				Logger.Error("Failed to close the exam event collectors.", e);
			}
		}

		private void Peripheral_Changed()
		{
			Interlocked.Exchange(ref scanRequested, 1);
		}

		private void UpdateDevices(long now)
		{
			var current = peripheralMonitor.ReadConnectedDevices(requiredWebcamId);
			var changes = new List<Peripheral>();

			if (!seeded && !string.IsNullOrEmpty(requiredWebcamId) && !current.ContainsKey(requiredWebcamId))
			{
				changes.Add(Device(requiredWebcamId, "webcam", false));
			}

			foreach (var entry in current)
			{
				if (!connectedDevices.ContainsKey(entry.Key))
				{
					changes.Add(Device(entry.Key, entry.Value, true));
				}
			}

			foreach (var entry in connectedDevices)
			{
				if (!current.ContainsKey(entry.Key))
				{
					changes.Add(Device(entry.Key, entry.Value, false));
				}
			}

			if (seeded)
			{
				log.PeripheralsChanged(changes, now);
			}
			else
			{
				log.SeedPeripherals(changes, now);
				seeded = true;
			}

			connectedDevices.Clear();

			foreach (var entry in current)
			{
				connectedDevices.Add(entry.Key, entry.Value);
			}
		}

		private Peripheral Device(string instanceId, string type, bool connected)
		{
			var required = instanceId.Equals(requiredWebcamId, StringComparison.OrdinalIgnoreCase);
			var id = Context.HashAlgorithm.GenerateHashFor($"{pseudonymSalt}:device:{instanceId.ToUpperInvariant()}");

			return new Peripheral(id, type, connected, required, permitted: true);
		}
	}
}
