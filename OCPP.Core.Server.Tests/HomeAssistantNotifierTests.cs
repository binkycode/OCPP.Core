using System.Net;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using OCPP.Core.Server;
using OCPP.Core.Server.Extensions.Interfaces;

namespace OCPP.Core.Server.Tests;

public class HomeAssistantNotifierTests
{
    private const string Url = "http://ha.test:8123/api/webhook/test-hook";

    private static IConfiguration Config(string? url) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [HomeAssistantNotifier.ConfigKey] = url })
            .Build();

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;
        public List<(HttpMethod Method, Uri? Uri, string Body, string? MediaType)> Requests { get; } = new();

        public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? respond = null)
        {
            _respond = respond ?? ((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add((request.Method, request.RequestUri, body, request.Content?.Headers.ContentType?.MediaType));
            return await _respond(request, cancellationToken);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("ftp://ha.test/hook")]
    public async Task Disabled_without_valid_url(string? url)
    {
        var handler = new FakeHandler();
        var notifier = new HomeAssistantNotifier(Config(url), null, handler);

        Assert.False(notifier.Enabled);
        await notifier.Notify(AuthAction.Authorize, "TAG", "CP1", 0);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(AuthAction.Authorize, 0, "authorize")]
    [InlineData(AuthAction.StartStransaction, 1, "start")]
    [InlineData(AuthAction.StopTransaction, 2, "stop")]
    public async Task Posts_json_without_charge_tag(AuthAction action, int connector, string expectedActie)
    {
        var handler = new FakeHandler();
        var notifier = new HomeAssistantNotifier(Config(Url), null, handler);

        await notifier.Notify(action, "SECRET-TAG-123", "ENECO_G45102", connector);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal(Url, req.Uri?.ToString());
        Assert.Equal("application/json", req.MediaType);
        Assert.DoesNotContain("SECRET-TAG-123", req.Body);

        var json = JObject.Parse(req.Body);
        Assert.Equal(3, json.Count);
        Assert.Equal(expectedActie, (string?)json["actie"]);
        Assert.Equal("ENECO_G45102", (string?)json["chargepoint"]);
        Assert.Equal(connector, (int?)json["connector"]);
    }

    [Theory]
    [InlineData(AuthAction.StartStransaction)]
    [InlineData(AuthAction.StopTransaction)]
    public async Task Start_and_stop_without_tag_are_not_sent(AuthAction action)
    {
        var handler = new FakeHandler();
        var notifier = new HomeAssistantNotifier(Config(Url), null, handler);

        await notifier.Notify(action, "", "CP1", 1);
        await notifier.Notify(action, null!, "CP1", 1);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Failing_endpoint_never_throws()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("connection refused"));
        var notifier = new HomeAssistantNotifier(Config(Url), null, handler);

        await notifier.Notify(AuthAction.Authorize, "TAG", "CP1", 0);   // completes without exception
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Hanging_endpoint_returns_immediately_and_times_out()
    {
        var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var notifier = new HomeAssistantNotifier(Config(Url), null, handler);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Task background = notifier.Notify(AuthAction.Authorize, "TAG", "CP1", 0);
        Assert.True(sw.ElapsedMilliseconds < 500, $"Notify blocked for {sw.ElapsedMilliseconds} ms");

        await background;   // the HttpClient timeout ends it, without an exception
        Assert.InRange(sw.Elapsed, TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(10));
    }
}
