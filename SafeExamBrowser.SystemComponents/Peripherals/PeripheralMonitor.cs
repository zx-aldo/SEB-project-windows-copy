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
			var query = new ObjectQuery("SELECT PNPDeviceID, PNPClass, Present, ConfigManagerErrorCode, Service FROM Win32_PnPEntity");
			var options = new EnumerationOptions { Rewindable = false, Timeout = TimeSpan.FromSeconds(3) };

			using (var searcher = new ManagementObjectSearcher(scope, query, options))
			using (var results = searcher.Get())
			{
				foreach (ManagementObject device in results)
				{
					using (device)
					{
						var id = device["PNPDeviceID"] as string;

						// Some device providers leave Present empty and mark disconnected devices with problem code 45.
						var present = device["Present"] is bool isPresent
							? isPresent
							: !Equals(device["ConfigManagerErrorCode"], 45u);

						if (string.IsNullOrEmpty(id) || !present)
						{
							continue;
						}

						if (id.Equals(requiredWebcamId, StringComparison.OrdinalIgnoreCase))
						{
							devices[id] = "webcam";
						}
						else
						{
							var type = GetDeviceType(id, device["PNPClass"] as string, device["Service"] as string);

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

		private static string GetDeviceType(string id, string deviceClass, string service)
		{
			if (id.StartsWith(@"USBSTOR\", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(service, "UASPStor", StringComparison.OrdinalIgnoreCase))
			{
				return "storage";
			}

			if (!id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) &&
				!id.StartsWith(@"HID\VID_", StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

			if (string.Equals(service, "usbvideo", StringComparison.OrdinalIgnoreCase))
			{
				return "webcam";
			}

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
					return id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) &&
						id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0 ? "usb_device" : null;
			}
		}
	}
}
