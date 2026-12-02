using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Domino;
using FluentAssertions;
using Infrastructure.Domino;

namespace IntegrationTests.Infrastructure;

public sealed class PlayerHttpClientTests
{
    private static readonly string[] Endpoints = ["http://player0", "http://player1", "http://player2", "http://player3"];

    [Fact]
    public async Task RequestPlayAsync_ShouldSendGameIdAndTurnWithState()
    {
        Guid gameId = Guid.Parse("f47ac10b-58cc-4372-a567-0e02b2c3d479");
        using RecordingHandler handler = new();
        using HttpClient httpClient = new(handler);
        PlayerHttpClient sut = new(httpClient, Endpoints);
        PlayerPlayRequest request = new([], null, null, [], [], [], [], "p0", [0, 1, 2, 3, 4, 5, 6], gameId, 1);

        PlayerPlayResponse response = await sut.RequestPlayAsync(0, request, CancellationToken.None);

        response.Should().Be(new PlayerPlayResponse(0, "tail"));
        handler.RequestUri.Should().Be(new Uri("http://player0/play"));
        handler.Method.Should().Be(HttpMethod.Post);
        using JsonDocument document = JsonDocument.Parse(handler.Body!);
        document.RootElement.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo("table", "head", "tail", "p0", "p1", "p2", "p3", "to_play", "your_tiles", "game_id", "turn");
        document.RootElement.GetProperty("game_id").GetGuid().Should().Be(gameId);
        document.RootElement.GetProperty("turn").GetInt32().Should().Be(1);
        document.RootElement.GetProperty("your_tiles").EnumerateArray()
            .Select(tile => tile.GetInt32()).Should().Equal(request.YourTiles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendGameEndAsync_ShouldSendFinalTilesWithExpectedJsonNames(bool win)
    {
        int[] tiles = win ? [] : [0, 14, 19];
        using RecordingHandler handler = new();
        using HttpClient httpClient = new(handler);
        PlayerHttpClient sut = new(httpClient, Endpoints);

        Guid gameId = Guid.Parse("f47ac10b-58cc-4372-a567-0e02b2c3d479");
        await sut.SendGameEndAsync(2, new GameEndNotification(win, tiles, gameId, 25, "p2", "blocked", win ? "Team0" : "Team1"), CancellationToken.None);

        handler.RequestUri.Should().Be(new Uri("http://player2/end"));
        handler.Method.Should().Be(HttpMethod.Post);
        using JsonDocument document = JsonDocument.Parse(handler.Body!);
        document.RootElement.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo("win", "your_tiles", "game_id", "turn", "player", "reason", "winning_team");
        document.RootElement.GetProperty("player").GetString().Should().Be("p2");
        document.RootElement.GetProperty("reason").GetString().Should().Be("blocked");
        document.RootElement.GetProperty("winning_team").GetString().Should().Be(win ? "Team0" : "Team1");
        document.RootElement.GetProperty("game_id").GetGuid().Should().Be(gameId);
        document.RootElement.GetProperty("turn").GetInt32().Should().Be(25);
        document.RootElement.GetProperty("win").GetBoolean().Should().Be(win);
        document.RootElement.GetProperty("your_tiles").EnumerateArray()
            .Select(tile => tile.GetInt32()).Should().Equal(tiles);
    }

    [Theory]
    [InlineData("""{"position":"head"}""")]
    [InlineData("""{"tile":"3","position":"head"}""")]
    [InlineData("""{"tile":null,"position":"head"}""")]
    [InlineData("""{"tile":3,"position":1}""")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    public async Task RequestPlayAsync_ShouldRejectMalformedResponses(string body)
    {
        using StaticResponseHandler handler = new(body);
        using HttpClient httpClient = new(handler);
        PlayerHttpClient sut = new(httpClient, Endpoints);

        Func<Task> action = () => sut.RequestPlayAsync(0, new PlayerPlayRequest([], null, null, [], [], [], [], "p0", [27], Guid.NewGuid(), 1), CancellationToken.None);

        (await action.Should().ThrowAsync<InvalidPlayerResponseException>()).Which.Message.Should().StartWith("The player returned");
    }

    [Theory]
    [InlineData("""{"tile":3,"position":"HEAD"}""", 3, "HEAD")]
    [InlineData("""{"tile":-1,"position":"","reasoning":"ignored"}""", -1, "")]
    [InlineData("""{"tile":0}""", 0, null)]
    public async Task RequestPlayAsync_ShouldPassThroughParsableResponsesForGameValidation(string body, int tile, string? position)
    {
        using StaticResponseHandler handler = new(body);
        using HttpClient httpClient = new(handler);
        PlayerHttpClient sut = new(httpClient, Endpoints);

        PlayerPlayResponse response = await sut.RequestPlayAsync(0, new PlayerPlayRequest([], null, null, [], [], [], [], "p0", [27], Guid.NewGuid(), 1), CancellationToken.None);

        response.Should().Be(new PlayerPlayResponse(tile, position));
    }

    private sealed class StaticResponseHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        public HttpMethod? Method { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            Method = request.Method;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { tile = 0, position = "tail" })
            };
        }
    }
}