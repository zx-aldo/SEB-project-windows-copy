/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SafeExamBrowser.Client.ExamEvents;

namespace SafeExamBrowser.Client.UnitTests
{
	[TestClass]
	public class ExamEventLogTests
	{
		[TestMethod]
		public void FocusThreshold_CorrelatesOnlyWithTheActiveOutage()
		{
			using (var output = new StringWriter())
			{
				var log = CreateLog(output);
				log.FocusChanged(true, 0);
				log.ConnectivityChanged(true, 0);
				log.FocusChanged(false, 500);
				log.ConnectivityChanged(false, 1000);
				log.ConnectivityChanged(false, 1500);
				log.CheckThresholds(10499);
				log.CheckThresholds(10500);
				log.CheckThresholds(10501);
				log.ConnectivityChanged(true, 11000);
				log.FocusChanged(true, 12000);
				log.ConnectivityChanged(false, 12000);
				log.ConnectivityChanged(true, 13000);

				var focus = Read(output, "focus_change");
				var network = Read(output, "connectivity_change");

				CollectionAssert.AreEqual(new[] { "warning", "suspicious", "suspicious" }, focus.Select(r => r["severity"].InnerText).ToArray());
				Assert.AreEqual("10000", focus[1]["payload"]["duration_ms"].InnerText);
				Assert.AreEqual("true", focus[1]["payload"]["threshold_exceeded"].InnerText);
				CollectionAssert.AreEqual(new[] { "warning", "suspicious", "warning", "warning" }, network.Select(r => r["severity"].InnerText).ToArray());
				Assert.AreEqual("10000", network[1]["payload"]["outage_duration_ms"].InnerText);
			}
		}

		[TestMethod]
		public void RequiredWebcam_EscalatesOncePerLossAfterFifteenSeconds()
		{
			using (var output = new StringWriter())
			{
				var log = CreateLog(output);
				var connected = new Peripheral("device", "webcam", true, true, true);
				var disconnected = new Peripheral("device", "webcam", false, true, true);

				log.SeedPeripherals(new[] { disconnected }, 0);
				log.CheckThresholds(16000);
				log.PeripheralsChanged(new[] { connected }, 17000);
				log.PeripheralsChanged(new[] { disconnected }, 18000);
				log.CheckThresholds(33000);
				Assert.AreEqual(3, Read(output, "peripheral_change").Length);
				log.CheckThresholds(33001);
				log.CheckThresholds(34000);

				var events = Read(output, "peripheral_change");

				CollectionAssert.AreEqual(new[] { "critical", "info", "suspicious", "critical" }, events.Select(r => r["severity"].InnerText).ToArray());
				Assert.AreEqual("device", events[3]["payload"]["device_id"].InnerText);
				Assert.AreEqual("true", events[3]["payload"]["required"].InnerText);
			}
		}

		[TestMethod]
		public void RestrictedShortcut_UsesRollingWindowAndCommonJsonFields()
		{
			using (var output = new StringWriter())
			{
				var log = CreateLog(output);

				for (var count = 0; count < 6; count++)
				{
					log.ShortcutAttempted("PrintScreen", "screenshot", count);
				}

				log.ShortcutAttempted("Alt+Tab", "switch_application", 5);
				log.ShortcutAttempted("PrintScreen", "screenshot", 300005);
				var events = Read(output, "restricted_shortcut");

				CollectionAssert.AreEqual(new[] { "info", "info", "warning", "warning", "warning", "suspicious", "info", "info" },
					events.Select(r => r["severity"].InnerText).ToArray());
				Assert.AreEqual("session", events[0]["session_id"].InnerText);
				Assert.AreEqual("user", events[0]["user_id"].InnerText);
				Assert.IsTrue(Guid.TryParse(events[0]["event_id"].InnerText, out _));
				Assert.AreEqual("2026-01-01T00:00:00.0000000Z", events[0]["timestamp"].InnerText);
				Assert.AreEqual("PrintScreen", events[0]["payload"]["shortcut"].InnerText);
				Assert.AreEqual("screenshot", events[0]["payload"]["operation"].InnerText);
				Assert.AreEqual("true", events[0]["payload"]["blocked"].InnerText);
			}
		}

		private static ExamEventLog CreateLog(TextWriter writer)
		{
			return new ExamEventLog(writer, "session", "user", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
		}

		private static XmlElement[] Read(StringWriter output, string eventType)
		{
			return output.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries)
				.Select(line =>
				{
					using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(line), XmlDictionaryReaderQuotas.Max))
					{
						var document = new XmlDocument();
						document.Load(reader);
						return document.DocumentElement;
					}
				})
				.Where(record => record["type"].InnerText == eventType)
				.ToArray();
		}
	}
}
