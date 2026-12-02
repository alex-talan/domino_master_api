using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Domino;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntegrationTests.WebApi;

public sealed class DominoEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient client;
    private readonly WebApplicationFactory<Program> factory;

    public DominoEndpointsTests(WebApplicationFactory<Program> factory)
    {
        this.factory = factory;
        client = factory.CreateClient();
    }

    [Theory]
    [InlineData("?games=0")]
    [InlineData("?games=-1")]
    [InlineData("?games=invalid")]
    [InlineData("?seed=-1")]
    [InlineData("?seed=abc")]
    public async Task PostStart_ShouldRejectInvalidQuery(string query)
    {
        using HttpResponseMessage response = await client.PostAsync($"/start{query}", null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("?games=3", 3)]
    public async Task PostStart_ShouldRunRequestedGamesWithoutPlayerSubscription(string query, int games)
    {
        StatelessPlayerClient player = new();
        RecordingStatisticsWriter writer = new();
        using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(player, writer);
        using HttpClient isolatedClient = isolatedFactory.CreateClient();

        using HttpResponseMessage response = await isolatedClient.PostAsync($"/start{query}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        player.GameIds.Should().HaveCount(games);
        writer.Writes.Should().Be(1);
        // The stub always passes, so p0 fails the opening and Team1 wins every game by forfeit.
        writer.Statistics!.Wins.Should().Equal(0, games);
        using JsonDocument summary = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        summary.RootElement.GetProperty("games_played").GetInt32().Should().Be(games);
        summary.RootElement.GetProperty("wins").EnumerateArray().Select(win => win.GetInt32()).Should().Equal(0, games);
        summary.RootElement.GetProperty("no_contest").GetInt32().Should().Be(0);
        summary.RootElement.GetProperty("mirrored").GetBoolean().Should().BeFalse();
        summary.RootElement.GetProperty("seed").ValueKind.Should().Be(JsonValueKind.Null);
        summary.RootElement.GetProperty("game_ids").EnumerateArray().Select(id => id.GetGuid()).Should().BeEquivalentTo(player.GameIds);
    }

    [Fact]
    public async Task PostStart_ShouldUseEndpointOverrideForThatBatchOnly()
    {
        StatelessPlayerClient player = new();
        RecordingStatisticsWriter writer = new();
        using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(player, writer);
        using HttpClient isolatedClient = isolatedFactory.CreateClient();
        string[] overrideEndpoints = ["http://localhost:8100", "http://localhost:5002", "http://127.0.0.1:8102", "http://localhost:5004"];

        using HttpResponseMessage overridden = await isolatedClient.PostAsJsonAsync("/start", new { player_endpoints = overrideEndpoints });
        using HttpResponseMessage configured = await isolatedClient.PostAsync("/start", null);

        overridden.StatusCode.Should().Be(HttpStatusCode.Accepted);
        configured.StatusCode.Should().Be(HttpStatusCode.Accepted);
        player.EndpointSets.Should().HaveCount(2);
        player.EndpointSets[0].Should().Equal(overrideEndpoints);
        player.EndpointSets[1].Should().Equal("http://localhost:5001", "http://localhost:5002", "http://localhost:5003", "http://localhost:5004");
    }

    [Theory]
    [InlineData("""{"player_endpoints":["http://localhost:1","http://localhost:2","http://localhost:3"]}""")]
    [InlineData("""{"player_endpoints":["http://localhost:1","http://localhost:2","http://localhost:3","ftp://localhost:4"]}""")]
    [InlineData("""{"player_endpoints":["http://localhost:1","http://localhost:2","http://localhost:3","http://evil.example:4"]}""")]
    [InlineData("""{"player_endpoints":["http://localhost:1","http://localhost:2","http://localhost:3","not a url"]}""")]
    public async Task PostStart_ShouldRejectInvalidEndpointOverride(string body)
    {
        StatelessPlayerClient player = new();
        using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(player, new RecordingStatisticsWriter());
        using HttpClient isolatedClient = isolatedFactory.CreateClient();
        using StringContent content = new(body, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await isolatedClient.PostAsync("/start", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        player.GameIds.Should().BeEmpty();
    }

    [Fact]
    public async Task PostStart_ShouldCompleteBatch_WhenClientDisconnects()
    {
        BlockingPlayerClient player = new();
        RecordingStatisticsWriter writer = new();
        using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(player, writer);
        using HttpClient isolatedClient = isolatedFactory.CreateClient();
        using CancellationTokenSource clientCancellation = new();

        Task<HttpResponseMessage> request = isolatedClient.PostAsync("/start", null, clientCancellation.Token);
        await player.FirstPlayRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // Cancelling the client aborts the server request (RequestAborted); the batch must keep running.
        clientCancellation.Cancel();
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        player.Release.SetResult();

        await writer.Written.Task.WaitAsync(TimeSpan.FromSeconds(10));
        writer.Statistics!.Wins.Should().Equal(0, 1);
        Func<Task> abandonedRequest = () => request.WaitAsync(TimeSpan.FromSeconds(10));
        await abandonedRequest.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task PostStart_ShouldReturnGatewayTimeoutAndSkipStatistics_WhenBatchTimesOut()
    {
        BlockingPlayerClient player = new();
        RecordingStatisticsWriter writer = new();
        using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(player, writer, ("Domino:BatchTimeoutSeconds", "1"));
        using HttpClient isolatedClient = isolatedFactory.CreateClient();

        using HttpResponseMessage response = await isolatedClient.PostAsync("/start", null);

        response.StatusCode.Should().Be(HttpStatusCode.GatewayTimeout);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        writer.Writes.Should().Be(0);
    }

    [Fact]
    public async Task PostStart_ShouldWriteGameLogAndRecordsForEveryGameOfTheBatch()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("domino-batch-");
        string gameLogPath = Path.Combine(directory.FullName, "games.log");
        string recordPath = Path.Combine(directory.FullName, "records", "games.jsonl");
        try
        {
            await File.WriteAllTextAsync(gameLogPath, "previous batch");
            StatelessPlayerClient player = new();
            using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(
                player, new RecordingStatisticsWriter(), ("Domino:GameLogPath", gameLogPath), ("Domino:GameRecordPath", recordPath));
            using HttpClient isolatedClient = isolatedFactory.CreateClient();

            using HttpResponseMessage response = await isolatedClient.PostAsync("/start?games=2&seed=7", null);

            response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            string[] gameLog = await File.ReadAllLinesAsync(gameLogPath);
            gameLog.Should().NotContain("previous batch");
            foreach (Guid gameId in player.GameIds)
            {
                gameLog.Should().Contain(line => line.Contains($"game_id:{gameId}", StringComparison.Ordinal) && line.Contains("TURN:1", StringComparison.Ordinal));
                gameLog.Count(line => line.Contains($"game_id:{gameId}", StringComparison.Ordinal) && line.Contains("Final Tiles", StringComparison.Ordinal)).Should().Be(4);
            }

            string[] records = await File.ReadAllLinesAsync(recordPath);
            records.Should().HaveCount(2);
            using JsonDocument first = JsonDocument.Parse(records[0]);
            JsonElement root = first.RootElement;
            root.GetProperty("schema").GetString().Should().Be("domino_game_record_v1");
            root.GetProperty("batch_seed").GetInt64().Should().Be(7);
            root.GetProperty("game_index").GetInt32().Should().Be(0);
            root.GetProperty("mirrored").GetBoolean().Should().BeFalse();
            root.GetProperty("endpoints").GetArrayLength().Should().Be(4);
            root.GetProperty("hands")[0].EnumerateArray().Select(tile => tile.GetInt32()).Should().Contain(27);
            JsonElement turn = root.GetProperty("turns")[0];
            turn.GetProperty("player").GetString().Should().Be("p0");
            turn.GetProperty("tile").GetInt32().Should().Be(-1);
            turn.GetProperty("accepted").GetBoolean().Should().BeFalse();
            turn.GetProperty("head_before").ValueKind.Should().Be(JsonValueKind.Null);
            JsonElement outcome = root.GetProperty("outcome");
            outcome.GetProperty("reason").GetString().Should().Be("forfeit");
            outcome.GetProperty("winning_team").GetInt32().Should().Be(1);
            outcome.GetProperty("winners").EnumerateArray().Select(seat => seat.GetString()).Should().Equal("p1", "p3");
            outcome.GetProperty("disqualified").EnumerateArray().Select(seat => seat.GetString()).Should().Equal("p0");
            outcome.GetProperty("blocker").ValueKind.Should().Be(JsonValueKind.Null);
            outcome.GetProperty("final_hands").GetArrayLength().Should().Be(4);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task GetStart_ShouldNotBeSupported()
    {
        HttpResponseMessage response = await client.GetAsync("/start");

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
    }

    private WebApplicationFactory<Program> CreateIsolatedFactory(
        IPlayerClientFactory playerClientFactory,
        IGameStatisticsWriter writer,
        params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Domino:GameLogPath", Path.Combine(Path.GetTempPath(), $"domino-games-{Guid.NewGuid():N}.log"));
            foreach ((string key, string value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPlayerClientFactory>();
                services.RemoveAll<IGameStatisticsWriter>();
                services.AddSingleton(playerClientFactory);
                services.AddSingleton(writer);
            });
        });

    private class StatelessPlayerClient : IPlayerClient, IPlayerClientFactory
    {
        public List<Guid> GameIds { get; } = [];

        public List<IReadOnlyList<string>> EndpointSets { get; } = [];

        public IPlayerClient Create(IReadOnlyList<string> playerEndpoints)
        {
            EndpointSets.Add(playerEndpoints);
            return this;
        }

        public virtual Task<PlayerPlayResponse> RequestPlayAsync(int playerIndex, PlayerPlayRequest request, CancellationToken cancellationToken)
        {
            if (!GameIds.Contains(request.GameId))
            {
                GameIds.Add(request.GameId);
            }

            return Task.FromResult(new PlayerPlayResponse(-1, string.Empty));
        }

        public Task SendGameEndAsync(int playerIndex, GameEndNotification notification, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class BlockingPlayerClient : StatelessPlayerClient
    {
        public TaskCompletionSource FirstPlayRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task<PlayerPlayResponse> RequestPlayAsync(int playerIndex, PlayerPlayRequest request, CancellationToken cancellationToken)
        {
            FirstPlayRequested.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return await base.RequestPlayAsync(playerIndex, request, cancellationToken);
        }
    }

    private sealed class RecordingStatisticsWriter : IGameStatisticsWriter
    {
        public int Writes { get; private set; }

        public BatchStatistics? Statistics { get; private set; }

        public TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WriteAsync(BatchStatistics statistics, CancellationToken cancellationToken)
        {
            Writes++;
            Statistics = statistics;
            Written.TrySetResult();
            return Task.CompletedTask;
        }
    }
}
