using System.Net;
using System.Net.Http.Json;
using Backend.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared;
using Xunit;

namespace Tests;

public class RoundTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _client;

    public RoundTests()
    {
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureServices(services =>
                services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={_path}")));
        });
        _client = _app.CreateClient();
    }

    public void Dispose()
    {
        _app.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public async Task BidRound_GivesAndTakesThePointsOfTheBids()
    {
        var match = await Create(41);

        Assert.Equal(HttpStatusCode.OK, (await Save(match, 1, Bids(match, (8, true), (5, false), (2, true), (3, true)))).StatusCode);

        Assert.Equal([16, -10, 2, 3], await Scores(match));
    }

    [Theory]
    [InlineData(2, 3, 3, 2, false)]
    [InlineData(5, 5, 4, 2, true)]
    [InlineData(10, 2, 2, 2, false)]
    [InlineData(0, 5, 5, 5, false)]
    public async Task BidRound_RefusesImpossibleBids(int a, int b, int c, int d, bool made)
    {
        var match = await Create(41);

        var response = await Save(match, 1, Bids(match, (a, made), (b, made), (c, made), (d, made)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([0, 0, 0, 0], await Scores(match));
    }

    [Fact]
    public async Task LeekhaRound_CountsTheCards()
    {
        var match = await Create(101);

        Assert.Equal(HttpStatusCode.OK, (await Save(match, 1, Cards(match, 0, 1, 5, 0, 8, 0))).StatusCode);

        Assert.Equal([18, 10, 8, 0], await Scores(match));
    }

    [Theory]
    [InlineData(5, 0, 7, 0)]
    [InlineData(14, 0, 0, -1)]
    public async Task LeekhaRound_RefusesTheWrongNumberOfHearts(int a, int b, int c, int d)
    {
        var match = await Create(101);

        Assert.Equal(HttpStatusCode.BadRequest, (await Save(match, 1, Cards(match, 0, 1, a, b, c, d))).StatusCode);
    }

    [Fact]
    public async Task Round_IsRefusedWithAMissingOrRepeatedPlayer()
    {
        var match = await Create(101);
        var players = Cards(match, 0, 1, 13, 0, 0, 0);

        Assert.Equal(HttpStatusCode.BadRequest, (await Save(match, 1, players[..3])).StatusCode);
        players[3].PlayerId = players[2].PlayerId;
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(match, 1, players)).StatusCode);
    }

    [Fact]
    public async Task SameRound_IsSavedOnlyOnce()
    {
        var match = await Create(101);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Save(match, 1, Cards(match, 0, 1, 13, 0, 0, 0))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal([26, 10, 0, 0], await Scores(match));
    }

    [Fact]
    public async Task UndoRound_RestoresEveryone()
    {
        var match = await Create(41);
        await Save(match, 1, Bids(match, (5, true), (2, true), (2, true), (2, true)));
        await Save(match, 2, Bids(match, (5, false), (2, true), (2, true), (2, true)));

        Assert.Equal(HttpStatusCode.Conflict, (await Undo(match, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Undo(match, 2)).StatusCode);

        Assert.Equal([10, 2, 2, 2], await Scores(match));
        Assert.Single((await _client.GetFromJsonAsync<List<RoundDto>>($"/api/match/{match.Id}/rounds"))!);
        Assert.Equal(4, (await History(match)).Count);
    }

    [Fact]
    public async Task UndoRound_WaitsForLaterCorrections()
    {
        var match = await Create(101);
        await Save(match, 1, Cards(match, 0, 1, 13, 0, 0, 0));
        var ofTheRound = (await History(match))[0];
        await _client.PutAsync($"/api/match/{match.Id}/player/{match.Players[0].Id}/score?amount=1&operation=increase", null);

        Assert.Equal(HttpStatusCode.Conflict, (await Undo(match, 1)).StatusCode);
        await _client.PostAsync($"/api/match/{match.Id}/history/{(await History(match))[0].Id}/undo", null);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"/api/match/{match.Id}/history/{ofTheRound.Id}/undo", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Undo(match, 1)).StatusCode);

        Assert.Equal([0, 0, 0, 0], await Scores(match));
    }

    [Fact]
    public async Task DecidedMatch_TakesNoMoreRounds()
    {
        var match = await Create(41);
        await Save(match, 1, Bids(match, (9, true), (2, true), (2, false), (2, false)));
        await Save(match, 2, Bids(match, (9, true), (2, true), (2, false), (2, false)));

        Assert.Equal(HttpStatusCode.BadRequest, (await Save(match, 3, Bids(match, (5, true), (2, true), (2, true), (2, true)))).StatusCode);
    }

    [Fact]
    public async Task Reset_KeepsTheTeams()
    {
        var match = await Create(41);
        await _client.PutAsync($"/api/match/{match.Id}/player/{match.Players[1].Id}/team?team=2", null);
        await _client.PutAsync($"/api/match/{match.Id}/player/{match.Players[2].Id}/team?team=1", null);

        var response = await _client.PostAsync($"/api/match/{match.Id}/reset", null);
        var id = (await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id;

        Assert.Equal([1, 2, 1, 2], (await Load(id)).Players.Select(p => p.Team));
    }

    private async Task<GameMatch> Create(int maxScore)
    {
        var response = await _client.PostAsJsonAsync("/api/match", new MatchRequestDto
        {
            GameName = "Test", MaxScore = maxScore, PlayersLocked = true, TwoTeamMode = true, PlayerNames = ["P1", "P2", "P3", "P4"]
        });
        return await Load((await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id);
    }

    private async Task<GameMatch> Load(string id) => (await _client.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!;

    private async Task<List<int>> Scores(GameMatch match) => (await Load(match.Id)).Players.Select(p => p.Score).ToList();

    private async Task<List<ScoreEntry>> History(GameMatch match) =>
        (await _client.GetFromJsonAsync<List<ScoreEntry>>($"/api/match/{match.Id}/history"))!;

    private Task<HttpResponseMessage> Save(GameMatch match, int number, List<RoundPlayerDto> players) =>
        _client.PostAsJsonAsync($"/api/match/{match.Id}/rounds", new RoundRequestDto { Number = number, Players = players });

    private Task<HttpResponseMessage> Undo(GameMatch match, int number) =>
        _client.PostAsync($"/api/match/{match.Id}/rounds/{number}/undo", null);

    private static List<RoundPlayerDto> Bids(GameMatch match, params (int Bid, bool Made)[] bids) =>
        match.Players.Zip(bids, (p, b) => new RoundPlayerDto { PlayerId = p.Id, Bid = b.Bid, Made = b.Made }).ToList();

    private static List<RoundPlayerDto> Cards(GameMatch match, int queen, int ten, params int[] hearts) =>
        match.Players.Select((p, i) => new RoundPlayerDto { PlayerId = p.Id, Hearts = hearts[i], HasQueen = i == queen, HasTen = i == ten }).ToList();
}
