using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32;
using SafeExamBrowser.Client.Telemetry;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.System;
using SafeExamBrowser.Monitoring.Contracts.System.Events;
using SafeExamBrowser.Settings.Logging;
using SafeExamBrowser.WindowsApi.Contracts;
using SafeExamBrowser.WindowsApi.Contracts.Events;

namespace SafeExamBrowser.Client.Responsibilities
{
	internal class TelemetryResponsibility : ClientResponsibility, ILogObserver
	{
		private const int CURSOR_INTERVAL_MS = 5000;

		private const int VK_LSHIFT = 0xA0;
		private const int VK_RSHIFT = 0xA1;

		private readonly ILogger rootLogger;
		private readonly INativeMethods nativeMethods;
		private readonly ISystemSentinel sentinel;
		private readonly TelemetryService telemetry;

		private Timer cursorTimer;
		private Guid keyboardHookId;
		private bool shiftPressed;

		internal TelemetryResponsibility(
			ClientContext context,
			ILogger moduleLogger,
			ILogger rootLogger,
			INativeMethods nativeMethods,
			ISystemSentinel sentinel,
			string endpointUrl = TelemetryService.DEFAULT_ENDPOINT) : base(context, moduleLogger)
		{
			this.rootLogger = rootLogger;
			this.nativeMethods = nativeMethods;
			this.sentinel = sentinel;
			this.telemetry = new TelemetryService(moduleLogger, endpointUrl);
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

		public void Notify(ILogContent content)
		{
			if (content is ILogMessage message)
			{
				var level = message.Severity.ToString().ToUpper();
				var text = TelemetryService.Escape(message.Message);
				var ts = message.DateTime.ToUniversalTime().ToString("o");
				telemetry.Send("log", Context.Settings.Browser.ConfigurationKey, $"{{\"level\":\"{level}\",\"message\":\"{text}\",\"ts\":\"{ts}\"}}");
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
			telemetry.CustomUserID = Context.Settings?.CustomUserID ?? string.Empty;
			Logger.Info($"[Telemetry] Started. Endpoint: {telemetry.EndpointUrl}");
			telemetry.Send("session_started", Context.Settings.Browser.ConfigurationKey, "{}");

			rootLogger.Subscribe(this);
			rootLogger.Info($"[Telemetry] CustomUserID = '{telemetry.CustomUserID}'");
			keyboardHookId = nativeMethods.RegisterKeyboardHook(KeyboardHookCallback);
			cursorTimer = new Timer(OnCursorTimerTick, null, CURSOR_INTERVAL_MS, CURSOR_INTERVAL_MS);
		}

		private void StopTelemetry()
		{
			cursorTimer?.Dispose();
			cursorTimer = null;

			if (keyboardHookId != default)
			{
				nativeMethods.DeregisterKeyboardHook(keyboardHookId);
				keyboardHookId = default;
			}

			rootLogger.Unsubscribe(this);

			telemetry.Send("session_stopped", Context.Settings.Browser.ConfigurationKey, "{}");
			telemetry.Dispose();

			Logger.Info("[Telemetry] Stopped.");
		}

		private void OnCursorTimerTick(object state)
		{
			var (x, y) = nativeMethods.GetCursorPosition();
			var timestamp = DateTime.UtcNow.ToString("o");
			telemetry.Send("cursor_position", Context.Settings.Browser.ConfigurationKey, $"{{\"x\":{x},\"y\":{y},\"ts\":\"{timestamp}\"}}");
		}

		private bool KeyboardHookCallback(int keyCode, KeyModifier modifier, KeyState state)
		{
			if (keyCode == VK_LSHIFT || keyCode == VK_RSHIFT)
			{
				shiftPressed = state == KeyState.Pressed;
			}

			if (state != KeyState.Pressed)
			{
				return false;
			}

			var modifiers = BuildModifierList(modifier);
			var keyName = GetKeyName(keyCode);
			var isCombo = modifiers.Count > 0;
			var timestamp = DateTime.UtcNow.ToString("o");
			var modifiersJson = BuildModifiersJson(modifiers);

			telemetry.Send("key_press", Context.Settings.Browser.ConfigurationKey, $"{{\"keyCode\":{keyCode},\"keyName\":\"{keyName}\",\"modifiers\":{modifiersJson},\"isCombo\":{(isCombo ? "true" : "false")},\"ts\":\"{timestamp}\"}}");

			return false;
		}

		private List<string> BuildModifierList(KeyModifier modifier)
		{
			var list = new List<string>();

			if (modifier.HasFlag(KeyModifier.Ctrl))
				list.Add("Ctrl");
			if (modifier.HasFlag(KeyModifier.Alt))
				list.Add("Alt");
			if (shiftPressed)
				list.Add("Shift");

			return list;
		}

		private static string BuildModifiersJson(List<string> modifiers)
		{
			if (modifiers.Count == 0)
				return "[]";

			var parts = new string[modifiers.Count];
			for (var i = 0; i < modifiers.Count; i++)
				parts[i] = $"\"{modifiers[i]}\"";

			return "[" + string.Join(",", parts) + "]";
		}

		private static string GetKeyName(int keyCode)
		{
			switch (keyCode)
			{
				case 0x08: return "Backspace";
				case 0x09: return "Tab";
				case 0x0D: return "Enter";
				case 0x10: return "Shift";
				case 0x11: return "Ctrl";
				case 0x12: return "Alt";
				case 0x13: return "Pause";
				case 0x14: return "CapsLock";
				case 0x1B: return "Escape";
				case 0x20: return "Space";
				case 0x21: return "PageUp";
				case 0x22: return "PageDown";
				case 0x23: return "End";
				case 0x24: return "Home";
				case 0x25: return "Left";
				case 0x26: return "Up";
				case 0x27: return "Right";
				case 0x28: return "Down";
				case 0x2C: return "PrintScreen";
				case 0x2D: return "Insert";
				case 0x2E: return "Delete";
				case 0x5B: return "LWin";
				case 0x5C: return "RWin";
				case 0x70: return "F1";
				case 0x71: return "F2";
				case 0x72: return "F3";
				case 0x73: return "F4";
				case 0x74: return "F5";
				case 0x75: return "F6";
				case 0x76: return "F7";
				case 0x77: return "F8";
				case 0x78: return "F9";
				case 0x79: return "F10";
				case 0x7A: return "F11";
				case 0x7B: return "F12";
				case 0x90: return "NumLock";
				case 0x91: return "ScrollLock";
				case 0xA0: return "LShift";
				case 0xA1: return "RShift";
				case 0xA2: return "LCtrl";
				case 0xA3: return "RCtrl";
				case 0xA4: return "LAlt";
				case 0xA5: return "RAlt";
				default:
					if (keyCode >= 0x41 && keyCode <= 0x5A)
						return ((char)keyCode).ToString();
					if (keyCode >= 0x30 && keyCode <= 0x39)
						return ((char)keyCode).ToString();
					return $"VK_0x{keyCode:X2}";
			}
		}

		private void Sentinel_CursorChanged(SentinelEventArgs args)
		{
			telemetry.Send("cursor_config_changed", Context.Settings.Browser.ConfigurationKey, "{}");
		}

		private void Sentinel_SessionChanged(SessionSwitchReason reason)
		{
			telemetry.Send("session_changed", Context.Settings.Browser.ConfigurationKey, $"{{\"reason\":\"{reason}\"}}");
		}
	}
}
