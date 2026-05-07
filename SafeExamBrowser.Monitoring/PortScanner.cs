using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts;

namespace SafeExamBrowser.Monitoring
{
	public class PortScanner : IPortScanner
	{
		private const string RDP_REGISTRY_KEY = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
		private const string RDP_DENY_VALUE = "fDenyTSConnections";
		private const int RDP_PORT = 3389;

		private static readonly int[] ForbiddenPorts =
		{
			5900,
			5901,
			5902,
			5903,
			4444,
			1177,
			6666,
			8888,
			1604,
			9999,
			65535,
		};

		private readonly ILogger logger;

		public PortScanner(ILogger logger)
		{
			this.logger = logger;
		}

		public IList<int> GetForbiddenActivePorts()
		{
			var detected = new List<int>();

			DetectRdpViaRegistry(detected);
			DetectViaSocketListeners(detected);

			return detected;
		}

		private void DetectRdpViaRegistry(List<int> detected)
		{
			try
			{
				using (var key = Registry.LocalMachine.OpenSubKey(RDP_REGISTRY_KEY))
				{
					if (key == null)
					{
						logger.Warn("RDP registry key not found.");
						return;
					}

					var value = key.GetValue(RDP_DENY_VALUE);

					if (value is int && (int)value == 0)
					{
						detected.Add(RDP_PORT);
						logger.Warn($"RDP is enabled on this system, port {RDP_PORT}.");
					}
					else
					{
						logger.Warn("RDP is disabled.");
					}
				}
			}
			catch (Exception e)
			{
				logger.Error("Failed to read RDP registry state!", e);
			}
		}

		private void DetectViaSocketListeners(List<int> detected)
		{
			try
			{
				var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
				var listeningPorts = new HashSet<int>(listeners.Select(x => x.Port));

				foreach (var port in ForbiddenPorts)
				{
					if (listeningPorts.Contains(port))
					{
						detected.Add(port);
						logger.Warn($"Forbidden TCP port {port} is actively listening on this system.");
					}
				}

				logger.Debug($"TCP socket scan complete. Checked {ForbiddenPorts.Length} ports, found {detected.Count} forbidden listeners.");
			}
			catch (Exception e)
			{
				logger.Error("Failed to scan TCP listeners!", e);
			}
		}
	}
}
