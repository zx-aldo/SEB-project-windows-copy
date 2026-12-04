/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SafeExamBrowser.Client.ExamEvents
{
	internal sealed class ExamEventLog
	{
		private readonly string sessionId;
		private readonly string userId;
		private readonly Action<string, string, string> emit;
		private readonly DateTime startedAtUtc;
		private readonly Dictionary<string, Queue<long>> shortcutAttempts =
			new Dictionary<string, Queue<long>>();
		private readonly Dictionary<string, PeripheralState> peripherals =
			new Dictionary<string, PeripheralState>(StringComparer.Ordinal);
		private bool? examFocused;
		private long? focusLostAt;
		private bool? networkAvailable;
		private long? outageStartedAt;
		private bool suspiciousDuringOutage;
		private int focusLosses;
		private bool focusEscalated;

		public ExamEventLog(Action<string, string, string> emit, string sessionId, string userId, DateTime startedAtUtc)
		{
			this.emit = emit;
			this.sessionId = sessionId;
			this.userId = userId;
			this.startedAtUtc = startedAtUtc;
		}

		public void ClipboardActionAttempted(string operation, bool blocked, long now)
		{
			Write(now, "clipboard_action", blocked ? "suspicious" : "info", new ClipboardPayload(operation, blocked));
		}

		public void FocusChanged(bool focused, long now)
		{
			if (examFocused == focused)
			{
				return;
			}

			var previous = examFocused.HasValue ? FocusState(examFocused.Value) : "unknown";
			examFocused = focused;
			if (!focused)
			{
				focusLostAt = now;
				focusEscalated = false;
				focusLosses++;
				WriteFocus(now, previous, "away", 0);
			}
			else if (focusLostAt.HasValue)
			{
				WriteFocus(now, "away", "focused", now - focusLostAt.Value);
				focusLostAt = null;
			}
		}

		public void ConnectivityChanged(bool available, long now)
		{
			if (networkAvailable == available)
			{
				return;
			}

			var previous = networkAvailable.HasValue ? "online" : "unknown";
			networkAvailable = available;
			if (!available)
			{
				outageStartedAt = now;
				suspiciousDuringOutage = false;
				Write(now, "connectivity_change", "warning", new ConnectivityPayload(previous, "offline", 0));
			}
			else if (available && outageStartedAt.HasValue)
			{
				var start = outageStartedAt.Value;
				var severity = suspiciousDuringOutage ? "suspicious" : "warning";
				outageStartedAt = null;
				Write(now, "connectivity_change", severity, new ConnectivityPayload("offline", "online", now - start));
			}
		}

		public void ShortcutAttempted(string shortcut, string operation, long now)
		{
			Queue<long> attempts;
			if (!shortcutAttempts.TryGetValue(shortcut, out attempts))
			{
				attempts = new Queue<long>();
				shortcutAttempts.Add(shortcut, attempts);
			}

			while (attempts.Count > 0 && now - attempts.Peek() >= 300000)
			{
				attempts.Dequeue();
			}

			attempts.Enqueue(now);
			if (attempts.Count > 6)
			{
				attempts.Dequeue();
			}

			var severity = attempts.Count <= 2 ? "info" : attempts.Count <= 5 ? "warning" : "suspicious";
			Write(now, "restricted_shortcut", severity, new ShortcutPayload(shortcut, operation, true));
		}

		public void SeedPeripherals(IEnumerable<Peripheral> devices, long now)
		{
			foreach (var device in devices)
			{
				var state = new PeripheralState(device);
				peripherals.Add(device.Id, state);

				if (device.Required && !device.Connected)
				{
					state.CriticalLogged = true;
					WritePeripheral(now, device, "unknown", "disconnected", "critical");
				}
			}
		}

		public void PeripheralsChanged(IEnumerable<Peripheral> devices, long now)
		{
			foreach (var device in devices)
			{
				PeripheralState state;
				if (!peripherals.TryGetValue(device.Id, out state))
				{
					state = new PeripheralState(device);
					peripherals.Add(device.Id, state);
					if (device.Connected)
					{
						WritePeripheral(now, device, "disconnected", "connected", "info");
					}
				}
				else if (state.Device.Connected != device.Connected)
				{
					state.Device = device;
					state.DisconnectedAt = device.Connected ? (long?)null : now;
					state.CriticalLogged = false;
					WritePeripheral(now, device, device.Connected ? "disconnected" : "connected",
						device.Connected ? "connected" : "disconnected", device.Connected ? "info" : "suspicious");
				}
			}
		}

		public void CheckThresholds(long now)
		{
			if (focusLostAt.HasValue && !focusEscalated && now - focusLostAt.Value >= 10000)
			{
				focusEscalated = true;
				WriteFocus(now, "away", "away", now - focusLostAt.Value);
			}

			foreach (var state in peripherals.Values)
			{
				if (state.Device.Required && state.DisconnectedAt.HasValue && !state.CriticalLogged &&
					now - state.DisconnectedAt.Value > 15000)
				{
					state.CriticalLogged = true;
					WritePeripheral(now, state.Device, "disconnected", "disconnected", "critical");
				}
			}
		}

		private static string FocusState(bool focused)
		{
			return focused ? "focused" : "away";
		}

		private void WriteFocus(long now, string previous, string current, long duration)
		{
			var exceeded = duration >= 10000;
			Write(now, "focus_change", exceeded ? "suspicious" : "warning",
				new FocusPayload(previous, current, duration, focusLosses, exceeded));
		}

		private void WritePeripheral(long now, Peripheral device, string previous, string current, string severity)
		{
			Write(now, "peripheral_change", severity,
				new PeripheralPayload(device.Type, device.Id, previous, current, device.Required, device.Permitted));
		}

		private void Write<T>(long now, string type, string severity, T payload)
		{
			var record = new ExamEvent<T>
			{
				EventId = Guid.NewGuid().ToString("D"),
				Timestamp = startedAtUtc.AddMilliseconds(now).ToString("O", CultureInfo.InvariantCulture),
				SessionId = sessionId,
				UserId = userId,
				Type = type,
				Severity = severity,
				Payload = payload
			};

			using (var buffer = new MemoryStream())
			{
				new DataContractJsonSerializer(typeof(ExamEvent<T>)).WriteObject(buffer, record);
				emit(record.Type, record.Timestamp, Encoding.UTF8.GetString(buffer.ToArray()));
			}

			if (severity == "suspicious" && outageStartedAt.HasValue && type != "connectivity_change")
			{
				suspiciousDuringOutage = true;
			}
		}

		private sealed class PeripheralState
		{
			public Peripheral Device;
			public long? DisconnectedAt;
			public bool CriticalLogged;

			public PeripheralState(Peripheral device)
			{
				Device = device;
			}
		}

		[DataContract]
		private sealed class ExamEvent<T>
		{
			[DataMember(Name = "event_id", Order = 0)] public string EventId;
			[DataMember(Name = "timestamp", Order = 1)] public string Timestamp;
			[DataMember(Name = "session_id", Order = 2)] public string SessionId;
			[DataMember(Name = "user_id", Order = 3)] public string UserId;
			[DataMember(Name = "type", Order = 4)] public string Type;
			[DataMember(Name = "severity", Order = 5)] public string Severity;
			[DataMember(Name = "payload", Order = 6)] public T Payload;
		}

		[DataContract]
		private sealed class FocusPayload
		{
			[DataMember(Name = "previous_state", Order = 0)] public string Previous;
			[DataMember(Name = "current_state", Order = 1)] public string Current;
			[DataMember(Name = "duration_ms", Order = 2)] public long Duration;
			[DataMember(Name = "repeat_count", Order = 3)] public int RepeatCount;
			[DataMember(Name = "threshold_exceeded", Order = 4)] public bool ThresholdExceeded;

			public FocusPayload(string previous, string current, long duration, int repeatCount, bool thresholdExceeded)
			{
				Previous = previous;
				Current = current;
				Duration = duration;
				RepeatCount = repeatCount;
				ThresholdExceeded = thresholdExceeded;
			}
		}

		[DataContract]
		private sealed class PeripheralPayload
		{
			[DataMember(Name = "device_type", Order = 0)] public string DeviceType;
			[DataMember(Name = "device_id", Order = 1)] public string DeviceId;
			[DataMember(Name = "previous_state", Order = 2)] public string Previous;
			[DataMember(Name = "current_state", Order = 3)] public string Current;
			[DataMember(Name = "required", Order = 4)] public bool Required;
			[DataMember(Name = "permitted", Order = 5)] public bool Permitted;

			public PeripheralPayload(string deviceType, string deviceId, string previous, string current, bool required, bool permitted)
			{
				DeviceType = deviceType;
				DeviceId = deviceId;
				Previous = previous;
				Current = current;
				Required = required;
				Permitted = permitted;
			}
		}

		[DataContract]
		private sealed class ConnectivityPayload
		{
			[DataMember(Name = "previous_state", Order = 0)] public string Previous;
			[DataMember(Name = "current_state", Order = 1)] public string Current;
			[DataMember(Name = "outage_duration_ms", Order = 2)] public long Duration;

			public ConnectivityPayload(string previous, string current, long duration)
			{
				Previous = previous;
				Current = current;
				Duration = duration;
			}
		}

		[DataContract]
		private sealed class ClipboardPayload
		{
			[DataMember(Name = "operation", Order = 0)] public string Operation;
			[DataMember(Name = "field_id", Order = 1)] public string FieldId = null;
			[DataMember(Name = "character_count", Order = 2)] public int? CharacterCount = null;
			[DataMember(Name = "content_hash", Order = 3)] public string ContentHash = null;
			[DataMember(Name = "blocked", Order = 4)] public bool Blocked;

			public ClipboardPayload(string operation, bool blocked)
			{
				Operation = operation;
				Blocked = blocked;
			}
		}

		[DataContract]
		private sealed class ShortcutPayload
		{
			[DataMember(Name = "shortcut", Order = 0)] public string Shortcut;
			[DataMember(Name = "operation", Order = 1)] public string Operation;
			[DataMember(Name = "blocked", Order = 2)] public bool Blocked;

			public ShortcutPayload(string shortcut, string operation, bool blocked)
			{
				Shortcut = shortcut;
				Operation = operation;
				Blocked = blocked;
			}
		}
	}

	internal sealed class Peripheral
	{
		public readonly string Id;
		public readonly string Type;
		public readonly bool Connected;
		public readonly bool Required;
		public readonly bool Permitted;

		public Peripheral(string id, string type, bool connected, bool required, bool permitted)
		{
			Id = id;
			Type = type;
			Connected = connected;
			Required = required;
			Permitted = permitted;
		}
	}
}
