using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using OCPP.Core.Management.BackgroundServices.Models;

namespace OCPP.Core.Management.BackgroundServices.Impl
{
    public class ElsaClient(IHttpClientFactory httpClientFactory, IOptions<ElsaSettings> options) : IElsaClient
    {
        private readonly IHttpClientFactory httpClientFactory = httpClientFactory;
        private readonly ElsaSettings settings = options.Value;

        public bool IsConfigured => !string.IsNullOrWhiteSpace(settings.Url) && !string.IsNullOrWhiteSpace(settings.Key);

        public async Task<ElsaImportResult> ImportInvoiceAsync(byte[] excel, string title, DateOnly date, decimal amount)
        {
            using var form = new MultipartFormDataContent
            {
                { new StringContent(title), "title" },
                { new StringContent(settings.Contact ?? string.Empty), "contact" },
                { new StringContent(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), "date" },
                { new StringContent(amount.ToString("0.00", CultureInfo.InvariantCulture)), "amountExclVat" },
                { new StringContent("0"), "vatAmount" },
                { new ByteArrayContent(excel), "file", "rapport.xlsx" }
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{settings.Url.TrimEnd('/')}/api/integrations/ocpp/invoices") { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Key);
            request.Headers.Add("X-Elsa", "1");

            using var client = httpClientFactory.CreateClient();
            // Elsa converts the Excel file to PDF with LibreOffice during this call.
            client.Timeout = TimeSpan.FromMinutes(3);

            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                throw new HttpRequestException($"HTTP {(int)response.StatusCode} {body}".Trim());
            }

            return await response.Content.ReadFromJsonAsync<ElsaImportResult>();
        }
    }
}
