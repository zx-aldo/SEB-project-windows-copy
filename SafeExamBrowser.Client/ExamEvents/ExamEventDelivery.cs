/*
 * Copyright (c) 2026 ETH Zürich, IT Services
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using SafeExamBrowser.Client.Telemetry;
using SafeExamBrowser.Logging.Contracts;

namespace SafeExamBrowser.Client.ExamEvents
{
	internal sealed class ExamEventDelivery : IDisposable
	{
		private readonly string fallbackPath;
		private readonly ILogger logger;
		private readonly string telemetrySessionId;
		private readonly TelemetryService telemetry;
		private readonly BlockingCollection<PendingEvent> pending = new BlockingCollection<PendingEvent>();
		private readonly CancellationTokenSource shutdown = new CancellationTokenSource();
		private readonly Thread sender;
		private bool notedFallback;

		internal ExamEventDelivery(TelemetryService telemetry, string telemetrySessionId, string fallbackPath, ILogger logger)
		{
			this.telemetry = telemetry;
			this.telemetrySessionId = telemetrySessionId;
			this.fallbackPath = fallbackPath;
			this.logger = logger;
			sender = new Thread(SendEvents) { IsBackground = true, Name = "SEB exam event delivery" };
			sender.Start();
		}

		internal void Enqueue(string type, string timestamp, string json)
		{
			pending.Add(new PendingEvent(type, timestamp, json));
		}

		public void Dispose()
		{
			pending.CompleteAdding();
			shutdown.CancelAfter(TimeSpan.FromSeconds(5));
			sender.Join();
			shutdown.Dispose();
			pending.Dispose();
			telemetry.Dispose();
		}

		private void SendEvents()
		{
			foreach (var item in pending.GetConsumingEnumerable())
			{
				var error = Send(item);

				if (error != null)
				{
					SaveFallback(item.Json, error);
				}
			}
		}

		private string Send(PendingEvent item)
		{
			var token = shutdown.Token;
			var error = "Delivery was still pending when the exam closed.";

			while (!token.IsCancellationRequested)
			{
				try
				{
					var code = (int) telemetry.PostAsync(item.Type, telemetrySessionId, item.Timestamp, item.Json, token)
						.GetAwaiter().GetResult();

					if (code >= 200 && code < 300)
					{
						if (item.Type == "focus_change" || item.Type == "peripheral_change" || item.Type == "clipboard_action")
						{
							logger.Info($"Docker receiver accepted {item.Type} (HTTP {code}).");
						}

						return null;
					}

					error = $"The telemetry receiver returned HTTP {code}.";

					if (code != 408 && code != 429 && (code < 500 || code > 599))
					{
						return error;
					}
				}
				catch (HttpRequestException e)
				{
					error = e.Message;
				}
				catch (OperationCanceledException)
				{
					error = "The telemetry request was canceled or timed out.";
				}
				catch (Exception e)
				{
					return e.Message;
				}

				token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
			}

			return error;
		}

		private void SaveFallback(string json, string error)
		{
			try
			{
				File.AppendAllText(fallbackPath, json + Environment.NewLine, new UTF8Encoding(false));

				if (!notedFallback)
				{
					notedFallback = true;
					logger.Warn($"Saving undelivered exam events to '{fallbackPath}'. {error}");
				}
			}
			catch (Exception e)
			{
				logger.Error($"Could not save an undelivered exam event to '{fallbackPath}'.", e);
			}
		}

		private sealed class PendingEvent
		{
			internal readonly string Type;
			internal readonly string Timestamp;
			internal readonly string Json;

			internal PendingEvent(string type, string timestamp, string json)
			{
				Type = type;
				Timestamp = timestamp;
				Json = json;
			}
		}
	}
}
