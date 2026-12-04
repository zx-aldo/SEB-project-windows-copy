using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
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

		internal TelemetryService(ILogger logger, string endpointUrl = DEFAULT_ENDPOINT, HttpMessageHandler handler = null)
		{
			this.logger = logger;
			this.EndpointUrl = endpointUrl;
			this.httpClient = handler == null ? new HttpClient() : new HttpClient(handler);
			this.httpClient.Timeout = TimeSpan.FromSeconds(5);
		}

		internal void Send(string eventType, string sessionId, string jsonData)
		{
			var timestamp = DateTime.UtcNow.ToString("o");

			Task.Run(async () =>
			{
				try
				{
					await PostAsync(eventType, sessionId, timestamp, jsonData, CancellationToken.None);
				}
				catch (Exception e)
				{
					logger.Warn($"[Telemetry] Failed to send event '{eventType}': {e.Message}");
				}
			});
		}

		internal async Task<HttpStatusCode> PostAsync(string eventType, string sessionId, string timestamp, string jsonData, CancellationToken cancellationToken)
		{
			var payload = $"{{\"event\":\"{Escape(eventType)}\",\"timestamp\":\"{Escape(timestamp)}\",\"sessionId\":\"{Escape(sessionId)}\",\"customUserId\":\"{Escape(CustomUserID)}\",\"data\":{jsonData}}}";

			using (var content = new StringContent(payload, Encoding.UTF8, "application/json"))
			using (var response = await httpClient.PostAsync(EndpointUrl, content, cancellationToken).ConfigureAwait(false))
			{
				return response.StatusCode;
			}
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
