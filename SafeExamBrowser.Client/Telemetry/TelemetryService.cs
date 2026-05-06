using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using SafeExamBrowser.Logging.Contracts;

namespace SafeExamBrowser.Client.Telemetry
{
	internal class TelemetryService : IDisposable
	{
		internal const string DEFAULT_ENDPOINT = "http://localhost:5000/telemetry";

		private readonly HttpClient httpClient;
		private readonly ILogger logger;

		internal string EndpointUrl { get; set; }

		internal string CustomUserID { get; set; } = string.Empty;

		internal TelemetryService(ILogger logger, string endpointUrl = DEFAULT_ENDPOINT)
		{
			this.logger = logger;
			this.EndpointUrl = endpointUrl;
			this.httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
		}

		internal void Send(string eventType, string sessionId, string jsonData)
		{
			var timestamp = DateTime.UtcNow.ToString("o");
			var payload = $"{{\"event\":\"{Escape(eventType)}\",\"timestamp\":\"{timestamp}\",\"sessionId\":\"{sessionId}\",\"customUserId\":\"{Escape(CustomUserID)}\",\"data\":{jsonData}}}";

			Task.Run(async () =>
			{
				try
				{
					var content = new StringContent(payload, Encoding.UTF8, "application/json");
					await httpClient.PostAsync(EndpointUrl, content);
				}
				catch (Exception e)
				{
					logger.Warn($"[Telemetry] Failed to send event '{eventType}': {e.Message}");
				}
			});
		}

		public void Dispose()
		{
			httpClient?.Dispose();
		}

		internal static string Escape(string value)
		{
			return value?.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") ?? string.Empty;
		}
	}
}
