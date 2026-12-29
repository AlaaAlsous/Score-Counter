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

public class MatchEndpointTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _client;

    public MatchEndpointTests()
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
    public async Task AddPlayer_AtTheSameTime_KeepsTheLimitAndUniqueNames()
    {
        var match = await Create(new MatchRequestDto { GameName = "Test", MaxPlayers = 4 });

        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => AddPlayer(match.Id, $"P{i / 2}")));

        var players = (await Load(match.Id)).Players;
        Assert.Equal(4, players.Count);
        Assert.Equal(4, players.Select(p => p.Name).Distinct().Count());
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [Theory]
    [InlineData("amount=-5&operation=increase")]
    [InlineData("amount=0&operation=increase")]
    [InlineData("amount=5&operation=multiply")]
    public async Task Score_RefusesInvalidChanges(string query)
    {
        var match = await Create(new MatchRequestDto { GameName = "Test", PlayerNames = ["Anna"] });

        Assert.Equal(HttpStatusCode.BadRequest, (await Score(match, 0, query)).StatusCode);
        Assert.Equal(0, (await Load(match.Id)).Players[0].Score);
    }

    [Fact]
    public async Task HugeScores_DoNotBreakTheTeamTotal()
    {
        var match = await Create(new MatchRequestDto { GameName = "Test", TwoTeamMode = true, PlayerNames = ["Anna", "Bo", "Cia"] });
        for (var i = 0; i < 2; i++)
            await Score(match, i, $"newScore={int.MaxValue}");

        Assert.NotEmpty(MatchResults.WinningTeams(await Load(match.Id)));
    }

    [Theory]
    [InlineData("A\0", "Bo")]
    [InlineData("Test", "B\0")]
    public async Task NullCharacter_IsRefused(string gameName, string playerName)
    {
        var response = await _client.PostAsJsonAsync("/api/match", new MatchRequestDto { GameName = gameName, PlayerNames = [playerName] });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(41)]
    [InlineData(101)]
    public async Task CardGames_NeedExactlyFourPlayers(int maxScore)
    {
        var request = new MatchRequestDto { GameName = "Test", MaxScore = maxScore, PlayerNames = ["A", "B", "C"] };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/match", request)).StatusCode);

        request.PlayerNames.Add("D");
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("/api/match", request)).StatusCode);
    }

    [Fact]
    public async Task LockedPlayers_CannotBeRemoved()
    {
        var match = await Create(new MatchRequestDto { GameName = "Test", PlayersLocked = true, PlayerNames = ["Anna"] });

        var response = await _client.DeleteAsync($"/api/match/{match.Id}/player/{match.Players[0].Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownApiAddress_IsNotFoundButPagesGetTheApp()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/no-such-address")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/match/anything")).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/any/reset")]
    [InlineData("/any/clone")]
    public async Task NewMatches_AreLimitedPerDay(string address)
    {
        for (var i = 0; i < MatchLimits.NewMatchesPerDay; i++)
            await _client.PostAsJsonAsync("/api/match", new MatchRequestDto());

        var response = await _client.PostAsJsonAsync($"/api/match{address}", new MatchRequestDto { GameName = "Test" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Contains("tomorrow", await response.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public async Task NewMatches_AreCountedPerAccount()
    {
        for (var i = 0; i < MatchLimits.NewMatchesPerDay; i++)
            await _client.PostAsJsonAsync("/api/match", new MatchRequestDto());

        await _client.PostAsJsonAsync("/api/account/register",
            new RegisterRequestDto { Email = "anna@example.com", UserName = "anna", Password = "Test-password-1" });

        Assert.Equal(HttpStatusCode.Created,
            (await _client.PostAsJsonAsync("/api/match", new MatchRequestDto { GameName = "Test" })).StatusCode);
    }

    [Fact]
    public async Task Changes_AreLimitedPerMinuteButReadingIsNot()
    {
        var match = await Create(new MatchRequestDto { GameName = "Test", PlayerNames = ["Anna"] });
        var responses = new List<HttpStatusCode>();
        for (var i = 0; i < MatchLimits.ChangesPerMinute * 2 + 1; i++)
            responses.Add((await Score(match, 0, "amount=0&operation=increase")).StatusCode);

        Assert.True(responses.Take(MatchLimits.ChangesPerMinute).All(s => s == HttpStatusCode.BadRequest));
        Assert.Contains(HttpStatusCode.TooManyRequests, responses);
        Assert.Equal(match.Id, (await Load(match.Id)).Id);
    }

    private async Task<GameMatch> Create(MatchRequestDto request)
    {
        var response = await _client.PostAsJsonAsync("/api/match", request);
        return await Load((await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id);
    }

    private async Task<GameMatch> Load(string id) => (await _client.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!;

    private Task<HttpResponseMessage> AddPlayer(string id, string name) =>
        _client.PostAsync($"/api/match/{id}/player?playerName={name}", null);

    private Task<HttpResponseMessage> Score(GameMatch match, int player, string query) =>
        _client.PutAsync($"/api/match/{match.Id}/player/{match.Players[player].Id}/score?{query}", null);
}
