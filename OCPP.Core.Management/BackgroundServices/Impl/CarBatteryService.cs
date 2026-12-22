using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OCPP.Core.Management.BackgroundServices.Models;

namespace OCPP.Core.Management.BackgroundServices.Impl
{
    public class CarBatteryService(IHttpClientFactory httpClientFactory, IOptions<HomeAssistantSettings> options, ILogger<CarBatteryService> logger) : ICarBatteryService
    {
        private readonly HomeAssistantSettings settings = options.Value;

        public async Task<double?> GetStateOfChargeAsync()
        {
            if (string.IsNullOrWhiteSpace(settings.Url) || string.IsNullOrWhiteSpace(settings.Token) || string.IsNullOrWhiteSpace(settings.BatteryEntity))
            {
                return null;
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{settings.Url.TrimEnd('/')}/api/states/{Uri.EscapeDataString(settings.BatteryEntity)}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token);

                using var client = httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(2); // the overview page waits for this

                using var response = await client.SendAsync(request);
                response.EnsureSuccessStatusCode();

                // {"state": "62", ...}; "unknown" or "unavailable" when there is no value
                var entity = await response.Content.ReadFromJsonAsync<JsonElement>();
                if (double.TryParse(entity.GetProperty("state").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double soc) &&
                    soc >= 0 && soc <= 100)
                {
                    return soc;
                }
            }
            catch (Exception exp)
            {
                logger.LogWarning("CarBatteryService: No battery level from Home Assistant => {Message}", exp.Message);
            }
            return null;
        }
    }
}
