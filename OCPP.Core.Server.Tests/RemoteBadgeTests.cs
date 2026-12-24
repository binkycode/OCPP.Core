using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using OCPP.Core.Database;

namespace OCPP.Core.Server.Tests;

public sealed class RemoteBadgeTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Filename=:memory:");
    private readonly OCPPCoreContext _db;
    private readonly ControllerOCPP16 _controller;

    public RemoteBadgeTests()
    {
        _connection.Open();
        _db = new OCPPCoreContext(new DbContextOptionsBuilder<OCPPCoreContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _db.ChargePoints.AddRange(new ChargePoint { ChargePointId = "CP1" }, new ChargePoint { ChargePointId = "CP2" });
        _db.SaveChanges();
        _controller = new ControllerOCPP16(new ConfigurationBuilder().Build(), NullLoggerFactory.Instance,
            new ChargePointStatus { Id = "CP1" }, _db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private int AddTransaction(string tag, bool stopped, string chargePoint = "CP1", int connector = 1)
    {
        var tx = new Transaction
        {
            ChargePointId = chargePoint, ConnectorId = connector, StartTagId = tag,
            StartTime = DateTime.UtcNow, StopTime = stopped ? DateTime.UtcNow : null
        };
        _db.Transactions.Add(tx);
        _db.SaveChanges();
        return tx.TransactionId;
    }

    [Fact]
    public void Running_transaction_is_stopped()
    {
        AddTransaction("OLD", stopped: true);
        int running = AddTransaction("TAG", stopped: false);

        OCPPMessage msg = _controller.CreateRemoteBadgeRequest(1);

        Assert.Equal("RemoteStopTransaction", msg.Action);
        Assert.True(JToken.DeepEquals(new JObject { ["transactionId"] = running }, JObject.Parse(msg.JsonPayload)));
    }

    [Fact]
    public void Without_running_transaction_starts_with_last_tag_and_ignores_old_unclosed_ones()
    {
        AddTransaction("NEVER_CLOSED", stopped: false);
        AddTransaction("LAST", stopped: true);

        OCPPMessage msg = _controller.CreateRemoteBadgeRequest(1);

        Assert.Equal("RemoteStartTransaction", msg.Action);
        Assert.True(JToken.DeepEquals(new JObject { ["connectorId"] = 1, ["idTag"] = "LAST" }, JObject.Parse(msg.JsonPayload)));
    }

    [Fact]
    public void Other_chargepoints_and_connectors_do_not_count()
    {
        AddTransaction("A", stopped: false, chargePoint: "CP2");
        AddTransaction("B", stopped: false, connector: 2);

        Assert.Null(_controller.CreateRemoteBadgeRequest(1));
    }

    [Theory]
    [InlineData("RemoteStopTransaction", "Accepted", "stop")]
    [InlineData("RemoteStopTransaction", "Rejected", "stop")]
    [InlineData("RemoteStartTransaction", "Accepted", "start")]
    public async Task Answer_is_passed_to_the_caller(string action, string status, string actie)
    {
        var request = new OCPPMessage { MessageType = "2", Action = action, TaskCompletionSource = new TaskCompletionSource<string>() };

        _controller.ProcessAnswer(new OCPPMessage { MessageType = "3", JsonPayload = $"{{\"status\":\"{status}\"}}" }, request);

        JObject result = JObject.Parse(await request.TaskCompletionSource.Task.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(actie, (string?)result["actie"]);
        Assert.Equal(status, (string?)result["status"]);
    }

    [Fact]
    public async Task Invalid_answer_fails_instead_of_hanging()
    {
        var request = new OCPPMessage { MessageType = "2", Action = "RemoteStopTransaction", TaskCompletionSource = new TaskCompletionSource<string>() };

        _controller.ProcessAnswer(new OCPPMessage { MessageType = "3", JsonPayload = "{}" }, request);

        await Assert.ThrowsAnyAsync<Exception>(() => request.TaskCompletionSource.Task.WaitAsync(TimeSpan.FromSeconds(1)));
    }
}
