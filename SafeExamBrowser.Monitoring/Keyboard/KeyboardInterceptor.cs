/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.Keyboard;
using SafeExamBrowser.Settings.Monitoring;
using SafeExamBrowser.WindowsApi.Contracts;
using SafeExamBrowser.WindowsApi.Contracts.Events;

namespace SafeExamBrowser.Monitoring.Keyboard
{
	public class KeyboardInterceptor : IKeyboardInterceptor
	{
		private Guid? hookId;
		private readonly ILogger logger;
		private readonly INativeMethods nativeMethods;
		private readonly KeyboardSettings settings;
		private readonly Action<string, string> restrictedShortcutAttempted;
		private readonly Action<string, bool> clipboardActionAttempted;
		private readonly HashSet<Key> heldClipboardKeys = new HashSet<Key>();
		private readonly HashSet<Key> heldShortcutKeys = new HashSet<Key>();

		public KeyboardInterceptor(ILogger logger, INativeMethods nativeMethods, KeyboardSettings settings)
			: this(logger, nativeMethods, settings, null)
		{
		}

		public KeyboardInterceptor(ILogger logger, INativeMethods nativeMethods, KeyboardSettings settings, Action<string, string> restrictedShortcutAttempted)
			: this(logger, nativeMethods, settings, restrictedShortcutAttempted, null)
		{
		}

		public KeyboardInterceptor(ILogger logger, INativeMethods nativeMethods, KeyboardSettings settings,
			Action<string, string> restrictedShortcutAttempted, Action<string, bool> clipboardActionAttempted)
		{
			this.logger = logger;
			this.nativeMethods = nativeMethods;
			this.settings = settings;
			this.restrictedShortcutAttempted = restrictedShortcutAttempted;
			this.clipboardActionAttempted = clipboardActionAttempted;
		}

		public void Start()
		{
			hookId = nativeMethods.RegisterKeyboardHook(KeyboardHookCallback);
		}

		public void Stop()
		{
			if (hookId.HasValue)
			{
				nativeMethods.DeregisterKeyboardHook(hookId.Value);
				hookId = null;
				heldShortcutKeys.Clear();
				heldClipboardKeys.Clear();
			}
		}

		private bool KeyboardHookCallback(int keyCode, KeyModifier modifier, KeyState state)
		{
			var block = false;
			var key = KeyInterop.KeyFromVirtualKey(keyCode);

			block |= key == Key.Apps;
			block |= key == Key.Escape && modifier == KeyModifier.None && !settings.AllowEsc;
			block |= key == Key.F1 && !settings.AllowF1;
			block |= key == Key.F2 && !settings.AllowF2;
			block |= key == Key.F3 && !settings.AllowF3;
			block |= key == Key.F4 && !settings.AllowF4;
			block |= key == Key.F5 && !settings.AllowF5;
			block |= key == Key.F6 && !settings.AllowF6;
			block |= key == Key.F7 && !settings.AllowF7;
			block |= key == Key.F8 && !settings.AllowF8;
			block |= key == Key.F9 && !settings.AllowF9;
			block |= key == Key.F10 && !settings.AllowF10;
			block |= key == Key.F11 && !settings.AllowF11;
			block |= key == Key.F12 && !settings.AllowF12;
			block |= key == Key.LWin && !settings.AllowSystemKey;
			block |= key == Key.PrintScreen && !settings.AllowPrintScreen;
			block |= key == Key.RWin && !settings.AllowSystemKey;

			block |= modifier.HasFlag(KeyModifier.Alt) && key == Key.Escape && !settings.AllowAltEsc;
			block |= modifier.HasFlag(KeyModifier.Alt) && key == Key.F4 && !settings.AllowAltF4;
			block |= modifier.HasFlag(KeyModifier.Alt) && key == Key.Space;
			block |= modifier.HasFlag(KeyModifier.Alt) && key == Key.Tab;

			block |= modifier.HasFlag(KeyModifier.Ctrl) && key == Key.C && !settings.AllowCtrlC;
			block |= modifier.HasFlag(KeyModifier.Ctrl) && key == Key.Escape && !settings.AllowCtrlEsc;
			block |= modifier.HasFlag(KeyModifier.Ctrl) && key == Key.V && !settings.AllowCtrlV;
			block |= modifier.HasFlag(KeyModifier.Ctrl) && key == Key.X && !settings.AllowCtrlX;

			if (restrictedShortcutAttempted != null)
			{
				TrackRestrictedShortcut(key, modifier, state, block);
			}

			block |= modifier.HasFlag(KeyModifier.Injected) && !settings.AllowInjected;

			if (clipboardActionAttempted != null)
			{
				TrackClipboardAction(key, modifier, state, block);
			}

			if (block)
			{
				Log(key, keyCode, modifier, state);
			}

			return block;
		}

		private void TrackClipboardAction(Key key, KeyModifier modifier, KeyState state, bool blocked)
		{
			string operation;

			switch (key)
			{
				case Key.C:
					operation = "copy";
					break;
				case Key.X:
					operation = "cut";
					break;
				case Key.V:
					operation = "paste";
					break;
				default:
					return;
			}

			if (state == KeyState.Released)
			{
				heldClipboardKeys.Remove(key);
			}
			else if (state == KeyState.Pressed && heldClipboardKeys.Add(key) &&
				modifier.HasFlag(KeyModifier.Ctrl) && !modifier.HasFlag(KeyModifier.Alt))
			{
				clipboardActionAttempted(operation, blocked);
			}
		}

		private void TrackRestrictedShortcut(Key key, KeyModifier modifier, KeyState state, bool blocked)
		{
			if (state == KeyState.Released && heldShortcutKeys.Remove(key))
			{
				return;
			}

			// Some Print Screen presses reach the hook with only a key-up message.
			if (!blocked || (state != KeyState.Pressed && (state != KeyState.Released || key != Key.PrintScreen)))
			{
				return;
			}

			string shortcut, operation;

			switch (key)
			{
				case Key.PrintScreen:
					shortcut = "PrintScreen";
					operation = "screenshot";
					break;
				case Key.Tab when modifier.HasFlag(KeyModifier.Alt):
					shortcut = "Alt+Tab";
					operation = "switch_application";
					break;
				case Key.F4 when modifier.HasFlag(KeyModifier.Alt):
					shortcut = "Alt+F4";
					operation = "close_window";
					break;
				case Key.LWin:
				case Key.RWin:
					shortcut = "Windows";
					operation = "open_system_ui";
					break;
				default:
					return;
			}

			if (state == KeyState.Released || heldShortcutKeys.Add(key))
			{
				restrictedShortcutAttempted(shortcut, operation);
			}
		}

		private void Log(Key key, int keyCode, KeyModifier modifier, KeyState state)
		{
			var modifierFlags = Enum.GetValues(typeof(KeyModifier)).OfType<KeyModifier>().Where(m => m != KeyModifier.None && modifier.HasFlag(m));
			var modifiers = modifierFlags.Any() ? String.Join(" + ", modifierFlags) + " + " : string.Empty;

			logger.Info($"Blocked '{modifiers}{key}' ({key} = {keyCode}) when {state.ToString().ToLower()}.");
		}
	}
}
