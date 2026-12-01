/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Generic;
using System.Management;

namespace SafeExamBrowser.SystemComponents.Peripherals
{
	public sealed class PeripheralMonitor : IDisposable
	{
		private ManagementEventWatcher watcher;

		public event Action Changed;

		public void Start()
		{
			watcher = new ManagementEventWatcher(@"root\CIMV2", "SELECT * FROM Win32_DeviceChangeEvent WHERE EventType = 2 OR EventType = 3");
			watcher.EventArrived += DeviceChanged;
			watcher.Start();
		}

		public IDictionary<string, string> ReadConnectedDevices(string requiredWebcamId)
		{
			var devices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			var scope = new ManagementScope(@"root\CIMV2");
			var query = new ObjectQuery("SELECT PNPDeviceID, PNPClass FROM Win32_PnPEntity WHERE Present = TRUE");
			var options = new EnumerationOptions { Rewindable = false, Timeout = TimeSpan.FromSeconds(3) };

			using (var searcher = new ManagementObjectSearcher(scope, query, options))
			using (var results = searcher.Get())
			{
				foreach (ManagementObject device in results)
				{
					using (device)
					{
						var id = device["PNPDeviceID"] as string;

						if (string.IsNullOrEmpty(id))
						{
							continue;
						}

						if (id.Equals(requiredWebcamId, StringComparison.OrdinalIgnoreCase))
						{
							devices[id] = "webcam";
						}
						else if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"USBSTOR\", StringComparison.OrdinalIgnoreCase))
						{
							var type = GetDeviceType(device["PNPClass"] as string);

							if (type != null)
							{
								devices[id] = type;
							}
						}
					}
				}
			}

			return devices;
		}

		public void Dispose()
		{
			if (watcher != null)
			{
				watcher.EventArrived -= DeviceChanged;
				watcher.Dispose();
				watcher = null;
			}
		}

		private void DeviceChanged(object sender, EventArrivedEventArgs args)
		{
			Changed?.Invoke();
		}

		private static string GetDeviceType(string deviceClass)
		{
			switch (deviceClass?.ToLowerInvariant())
			{
				case "camera":
				case "image":
					return "webcam";
				case "diskdrive":
					return "storage";
				case "keyboard":
					return "keyboard";
				case "mouse":
					return "mouse";
				case "hidclass":
					return "human_interface_device";
				case "media":
					return "audio";
				default:
					return null;
			}
		}
	}
}
