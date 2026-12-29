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

public class MatchOwnerTests : IDisposable
{
    private const string Password = "Test-password-1";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _app;

    public MatchOwnerTests()
    {
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureServices(services =>
                services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={_path}")));
        });
    }

    public void Dispose()
    {
        _app.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Theory]
    [InlineData("POST", "/player?playerName=New")]
    [InlineData("PUT", "/player/{player}/score?amount=5&operation=increase")]
    [InlineData("PUT", "/player/{player}/name?newName=New")]
    [InlineData("PUT", "/player/{player}/team?team=2")]
    [InlineData("DELETE", "/player/{player}")]
    [InlineData("POST", "/history/{entry}/undo")]
    [InlineData("POST", "/teams?enabled=true")]
    [InlineData("POST", "/finish")]
    [InlineData("POST", "/reset")]
    [InlineData("POST", "/clone")]
    [InlineData("POST", "/join")]
    public async Task ProtectedMatch_IsChangedOnlyByItsOwner(string method, string address)
    {
        var anna = await Register("anna");
        var match = await Create(anna);
        await anna.PutAsync($"/api/match/{match.Id}/player/{match.Players[0].Id}/score?amount=1&operation=increase", null);
        var entry = (await anna.GetFromJsonAsync<List<ScoreEntry>>($"/api/match/{match.Id}/history"))![0];
        var url = $"/api/match/{match.Id}{address.Replace("{player}", match.Players[0].Id.ToString()).Replace("{entry}", entry.Id.ToString())}";

        var guest = await Send(_app.CreateClient(), method, url);
        var other = await Send(await Register("bob"), method, url);

        Assert.Equal(address == "/join" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, guest.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.True((await Send(anna, method, url)).IsSuccessStatusCode);
    }

    [Theory]
    [InlineData("rounds")]
    [InlineData("rounds/1/undo")]
    public async Task ProtectedMatch_TakesRoundsOnlyFromItsOwner(string address)
    {
        var id = (await Create(await Register("anna"))).Id;

        var response = await _app.CreateClient().PostAsJsonAsync($"/api/match/{id}/{address}", new RoundRequestDto());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedMatch_TellsWhoCanChangeIt()
    {
        var anna = await Register("anna");
        var id = (await Create(anna)).Id;

        var mine = await Load(anna, id);
        var theirs = await Load(_app.CreateClient(), id);

        Assert.True(mine is { OnlyOwnerEdits: true, CanEdit: true });
        Assert.True(theirs is { OnlyOwnerEdits: true, CanEdit: false });
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("clone")]
    public async Task CopyOfAProtectedMatch_IsProtected(string action)
    {
        var anna = await Register("anna");
        var id = (await Create(anna)).Id;

        var response = await anna.PostAsync($"/api/match/{id}/{action}", null);
        var copy = await Load(_app.CreateClient(), (await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id);

        Assert.NotEqual(id, copy.Id);
        Assert.False(copy.CanEdit);
    }

    [Fact]
    public async Task Guests_CannotCreateAProtectedMatch()
    {
        var response = await _app.CreateClient().PostAsJsonAsync("/api/match", new MatchRequestDto { GameName = "Test", OnlyOwnerEdits = true });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedMatch_IsInMyMatchesWithoutPlaying()
    {
        var anna = await Register("anna");
        var id = (await Create(anna)).Id;
        await anna.PostAsync($"/api/match/{id}/finish", null);

        var match = Assert.Single((await anna.GetFromJsonAsync<MyMatchesDto>("/api/account/matches"))!.Matches);

        Assert.Equal(id, match.Id);
        Assert.Null(match.PlayerName);
        Assert.Null(match.Score);
        Assert.Equal(PlayerResult.None, match.Result);
    }

    [Fact]
    public async Task DeletedAccount_OpensItsMatches()
    {
        var anna = await Register("anna");
        var id = (await Create(anna)).Id;

        Assert.True((await anna.PostAsJsonAsync("/api/account/delete", new DeleteAccountRequestDto { Password = Password })).IsSuccessStatusCode);

        var guest = _app.CreateClient();
        Assert.True((await Load(guest, id)).CanEdit);
        Assert.True((await guest.PostAsync($"/api/match/{id}/finish", null)).IsSuccessStatusCode);
    }

    private async Task<HttpClient> Register(string userName)
    {
        var client = _app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/account/register",
            new RegisterRequestDto { Email = $"{userName}@example.com", UserName = userName, Password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<GameMatch> Create(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/match",
            new MatchRequestDto { GameName = "Test", PlayerNames = ["P1", "P2"], OnlyOwnerEdits = true });
        return await Load(client, (await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id);
    }

    private static async Task<GameMatch> Load(HttpClient client, string id) =>
        (await client.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!;

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string url) =>
        client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));
}
