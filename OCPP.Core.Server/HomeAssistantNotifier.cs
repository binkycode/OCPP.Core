/*
 * OCPP.Core - https://github.com/dallmann-consulting/OCPP.Core
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */

using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using OCPP.Core.Server.Extensions.Interfaces;

namespace OCPP.Core.Server
{
    /// <summary>
    /// Sends a fire-and-forget POST to a Home Assistant webhook whenever a charge tag is presented
    /// (Authorize, or StartTransaction/StopTransaction with an idTag).
    /// The payload never contains the charge tag itself.
    /// Configuration: "HomeAssistant:WebhookUrl" (empty = disabled).
    /// </summary>
    public class HomeAssistantNotifier
    {
        public const string ConfigKey = "HomeAssistant:WebhookUrl";
        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

        private readonly HttpClient _httpClient;
        private readonly Uri _webhookUrl;
        private readonly ILogger _logger;

        public HomeAssistantNotifier(IConfiguration configuration, ILogger logger, HttpMessageHandler handler = null)
        {
            _logger = logger;
            string url = configuration?.GetValue<string>(ConfigKey);
            if (!string.IsNullOrWhiteSpace(url))
            {
                if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri) &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    _webhookUrl = uri;
                    _httpClient = handler != null ? new HttpClient(handler) : new HttpClient();
                    _httpClient.Timeout = Timeout;
                    _logger?.LogInformation("HomeAssistantNotifier => Enabled (host '{0}')", uri.Authority);
                }
                else
                {
                    _logger?.LogWarning("HomeAssistantNotifier => Invalid value for '{0}' => disabled", ConfigKey);
                }
            }
        }

        public bool Enabled => _webhookUrl != null;

        public static string ActionName(AuthAction action) => action switch
        {
            AuthAction.Authorize => "authorize",
            AuthAction.StartStransaction => "start",
            AuthAction.StopTransaction => "stop",
            _ => action.ToString().ToLowerInvariant()
        };

        public static string BuildPayload(AuthAction action, string chargePointId, int? connectorId)
        {
            return JsonConvert.SerializeObject(new
            {
                actie = ActionName(action),
                chargepoint = chargePointId,
                connector = connectorId ?? 0
            });
        }

        /// <summary>
        /// Starts the POST in the background and returns immediately. Never throws.
        /// Returns the background task (for tests); callers should not await it.
        /// </summary>
        public Task Notify(AuthAction action, string token, string chargePointId, int? connectorId)
        {
            try
            {
                if (!Enabled) return Task.CompletedTask;

                // Start/Stop without a charge tag (e.g. the car ends the session) is not a badge event
                if (action != AuthAction.Authorize && string.IsNullOrWhiteSpace(token)) return Task.CompletedTask;

                string payload = BuildPayload(action, chargePointId, connectorId);
                return Task.Run(() => PostAsync(payload));
            }
            catch (Exception exp)
            {
                _logger?.LogWarning(exp, "HomeAssistantNotifier => Error starting notification: {0}", exp.Message);
                return Task.CompletedTask;
            }
        }

        private async Task PostAsync(string payload)
        {
            try
            {
                using StringContent content = new StringContent(payload, Encoding.UTF8, "application/json");
                using HttpResponseMessage response = await _httpClient.PostAsync(_webhookUrl, content).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    _logger?.LogInformation("HomeAssistantNotifier => Sent {0} (HTTP {1})", payload, (int)response.StatusCode);
                }
                else
                {
                    _logger?.LogWarning("HomeAssistantNotifier => Webhook answered HTTP {0} for {1}", (int)response.StatusCode, payload);
                }
            }
            catch (Exception exp)
            {
                _logger?.LogWarning("HomeAssistantNotifier => Webhook call failed for {0}: {1}", payload, exp.Message);
            }
        }
    }
}
