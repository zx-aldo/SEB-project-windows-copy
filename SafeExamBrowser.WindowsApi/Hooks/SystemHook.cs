/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using SafeExamBrowser.WindowsApi.Constants;
using SafeExamBrowser.WindowsApi.Contracts.Events;
using SafeExamBrowser.WindowsApi.Delegates;

namespace SafeExamBrowser.WindowsApi.Hooks
{
	internal class SystemHook
	{
		private readonly SystemEventCallback callback;
		private readonly uint eventId;
		private Dispatcher dispatcher;
		private EventDelegate eventDelegate;
		private IntPtr handle;
		private bool detachSuccess;

		internal Guid Id { get; }
		internal int DetachError { get; private set; }

		public SystemHook(SystemEventCallback callback, uint eventId)
		{
			this.callback = callback;
			this.eventId = eventId;
			this.Id = Guid.NewGuid();
		}

		internal void Attach()
		{
			dispatcher = Dispatcher.CurrentDispatcher;

			// IMPORTANT:
			// Ensures that the hook delegate does not get garbage collected prematurely, as it will be passed to unmanaged code.
			// Not doing so will result in a <c>CallbackOnCollectedDelegate</c> error and subsequent application crash!
			eventDelegate = new EventDelegate(LowLevelSystemProc);
			handle = User32.SetWinEventHook(eventId, eventId, IntPtr.Zero, eventDelegate, 0, 0, Constant.WINEVENT_OUTOFCONTEXT);

			if (handle == IntPtr.Zero)
			{
				throw new Win32Exception(Marshal.GetLastWin32Error());
			}
		}

		internal void Run()
		{
			// Out-of-context WinEvents arrive on the thread that registered the hook.
			try
			{
				Dispatcher.Run();
			}
			finally
			{
				detachSuccess = User32.UnhookWinEvent(handle);
				DetachError = detachSuccess ? 0 : Marshal.GetLastWin32Error();
			}
		}

		internal bool Detach()
		{
			if (Thread.CurrentThread == dispatcher.Thread)
			{
				throw new InvalidOperationException("Deregister the system event hook from outside its callback thread.");
			}

			dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
			dispatcher.Thread.Join();

			return detachSuccess;
		}

		private void LowLevelSystemProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
		{
			callback(hwnd);
		}
	}
}
