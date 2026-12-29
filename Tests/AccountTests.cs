using System.Net;
using System.Net.Http.Json;
using Backend.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Shared;
using Xunit;

namespace Tests;

public class AccountTests : IDisposable
{
    private const string Password = "a long password";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _app;

    public AccountTests()
    {
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.UseSetting("PublicUrl", "http://localhost");
            host.ConfigureServices(services =>
            {
                services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={_path}"));
            });
        });
    }

    public void Dispose()
    {
        _app.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public async Task Guest_CanCreateAndPlayAMatch()
    {
        var guest = _app.CreateClient();

        var id = await CreateMatch(guest, null, "Anna", "Bo");

        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync($"/api/match/{id}")).StatusCode);
        Assert.Null((await guest.GetFromJsonAsync<SessionDto>("/api/account"))!.Account);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/account/matches")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsync($"/api/match/{id}/join", null)).StatusCode);
    }

    [Fact]
    public async Task Register_LogsInAndLoginIgnoresTheCaseOfTheEmail()
    {
        var client = await Register("anna");
        Assert.Equal("anna", (await client.GetFromJsonAsync<SessionDto>("/api/account"))!.Account!.UserName);

        var other = _app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await Login(other, "ANNA@Example.com", Password)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Login(_app.CreateClient(), "anna@example.com", "wrong password")).StatusCode);
    }

    [Theory]
    [InlineData("anna@example.com", "someone", Password)]
    [InlineData("new@example.com", "ANNA", Password)]
    [InlineData("new@example.com", "a@b.se", Password)]
    [InlineData("new@example.com", "ab", Password)]
    [InlineData("not an email", "someone", Password)]
    [InlineData("new@example.com", "someone", "short")]
    public async Task Register_RefusesTakenAndInvalidValues(string email, string userName, string password)
    {
        await Register("anna");

        var response = await _app.CreateClient().PostAsJsonAsync("/api/account/register",
            new RegisterRequestDto { Email = email, UserName = userName, Password = password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_AcceptsSwedishLetters()
    {
        var client = await Register("Åsa_Öberg", "asa@example.com");

        Assert.Equal("Åsa_Öberg", (await client.GetFromJsonAsync<SessionDto>("/api/account"))!.Account!.UserName);
    }

    [Fact]
    public async Task MissingValue_IsABadRequest()
    {
        var response = await _app.CreateClient().PostAsJsonAsync("/api/account/login", new { email = (string?)null, password = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Join_AddsThePlayerOnceAndShowsTheMatch()
    {
        var anna = await Register("anna");
        var id = await CreateMatch(_app.CreateClient(), null, "Bo");

        Assert.Equal(HttpStatusCode.OK, (await anna.PostAsync($"/api/match/{id}/join", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anna.PostAsync($"/api/match/{id}/join", null)).StatusCode);

        var match = Assert.Single(await Matches(anna));
        Assert.Equal(("anna", 2, false), (match.PlayerName, match.PlayerCount, match.IsFinished));
    }

    [Fact]
    public async Task SameName_IsNeverLinkedByItself()
    {
        var anna = await Register("anna");

        await CreateMatch(_app.CreateClient(), "anna", "anna", "Bo");

        Assert.Empty(await Matches(anna));
    }

    [Fact]
    public async Task Claim_OnlyWorksForOnePlayerAndOneAccount()
    {
        var anna = await Register("anna");
        var bo = await Register("bosse");
        var id = await CreateMatch(_app.CreateClient(), null, "Anna", "Bo");
        var players = (await anna.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!.Players;

        Assert.Equal(HttpStatusCode.NoContent, (await Claim(anna, id, players[0].Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Claim(bo, id, players[0].Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Claim(anna, id, players[1].Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Claim(bo, "another-match", players[1].Id)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"/api/match/{id}/claim")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Claim(bo, id, players[0].Id)).StatusCode);
        Assert.Empty(await Matches(anna));
    }

    [Fact]
    public async Task RemovedPlayer_LeavesTheHistory()
    {
        var anna = await Register("anna");
        var id = await CreateMatch(anna, "anna", "anna", "Bo");
        var player = (await anna.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!.Players[0];

        await _app.CreateClient().DeleteAsync($"/api/match/{id}/player/{player.Id}");

        Assert.Empty(await Matches(anna));
    }

    [Theory]
    [InlineData("clone")]
    [InlineData("reset")]
    public async Task PlayingAgain_KeepsTheRightPlayer(string action)
    {
        var anna = await Register("anna");
        var id = await CreateMatch(anna, "anna", "Bo", "anna", "Cia");

        await _app.CreateClient().PostAsync($"/api/match/{id}/{action}", null);

        var matches = await Matches(anna);
        Assert.Equal(["anna", "anna"], matches.Select(m => m.PlayerName));
    }

    [Fact]
    public async Task Matches_ShowsTheResultAndPages()
    {
        var anna = await Register("anna");
        var first = await CreateMatch(anna, "anna", "anna", "Bo");
        var player = (await anna.GetFromJsonAsync<GameMatch>($"/api/match/{first}"))!.Players[0];
        await anna.PutAsync($"/api/match/{first}/player/{player.Id}/score?amount=5&operation=increase", null);
        await anna.PostAsync($"/api/match/{first}/finish", null);
        for (var i = 0; i < 20; i++) await CreateMatch(anna, "anna", "anna");

        var page = await anna.GetFromJsonAsync<MyMatchesDto>("/api/account/matches");
        var rest = await anna.GetFromJsonAsync<MyMatchesDto>("/api/account/matches?skip=20");

        Assert.Equal((20, true), (page!.Matches.Count, page.HasMore));
        var last = Assert.Single(rest!.Matches);
        Assert.False(rest.HasMore);
        Assert.Equal((first, 5, "Winner: anna", PlayerResult.Won), (last.Id, last.Score, last.Outcome, last.Result));
    }

    [Fact]
    public async Task ResetPassword_WorksOnceAndChangesThePassword()
    {
        await Register("anna");
        string token;
        using (var scope = _app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            token = await users.GeneratePasswordResetTokenAsync((await users.FindByEmailAsync("anna@example.com"))!);
        }
        var request = new ResetPasswordRequestDto { Email = "anna@example.com", Token = token, NewPassword = "another password" };
        var client = _app.CreateClient();

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/account/reset", request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/account/reset", request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Login(client, "anna@example.com", Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(client, "anna@example.com", "another password")).StatusCode);
    }

    [Fact]
    public async Task Forgot_GivesTheSameAnswerForAnUnknownEmail()
    {
        await Register("anna");
        var client = _app.CreateClient();

        foreach (var email in new[] { "anna@example.com", "nobody@example.com" })
            Assert.Equal(HttpStatusCode.NoContent,
                (await client.PostAsJsonAsync("/api/account/forgot", new ForgotPasswordRequestDto { Email = email })).StatusCode);
    }

    [Fact]
    public async Task ChangedPassword_LogsOutTheOtherDevicesAtOnce()
    {
        var anna = await Register("anna");
        var otherDevice = _app.CreateClient();
        await Login(otherDevice, "anna@example.com", Password);

        var change = new ChangePasswordRequestDto { CurrentPassword = Password, NewPassword = "another password" };
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PostAsJsonAsync("/api/account/password", change)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await anna.GetAsync("/api/account/matches")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/account/matches")).StatusCode);
    }

    [Fact]
    public async Task DeleteAccount_KeepsTheMatchForTheOthers()
    {
        var anna = await Register("anna");
        var otherDevice = _app.CreateClient();
        await Login(otherDevice, "anna@example.com", Password);
        var id = await CreateMatch(anna, "anna", "anna", "Bo");

        Assert.Equal(HttpStatusCode.BadRequest, (await anna.PostAsJsonAsync("/api/account/delete", new DeleteAccountRequestDto { Password = "wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PostAsJsonAsync("/api/account/delete", new DeleteAccountRequestDto { Password = Password })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.GetAsync("/api/account/matches")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/account/matches")).StatusCode);
        Assert.Equal(2, (await anna.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!.Players.Count);
        await Register("anna");
    }

    [Fact]
    public async Task TooManyAttempts_AreStopped()
    {
        var client = _app.CreateClient();
        for (var i = 0; i < 20; i++) await Login(client, "nobody@example.com", "x");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(client, "nobody@example.com", "x")).StatusCode);
    }

    private async Task<HttpClient> Register(string userName, string? email = null)
    {
        var client = _app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/account/register",
            new RegisterRequestDto { Email = email ?? $"{userName}@example.com", UserName = userName, Password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/account/login", new LoginRequestDto { Email = email, Password = password });

    private static Task<HttpResponseMessage> Claim(HttpClient client, string matchId, Guid playerId) =>
        client.PostAsync($"/api/match/{matchId}/player/{playerId}/claim", null);

    private static async Task<string> CreateMatch(HttpClient client, string? me, params string[] names)
    {
        var response = await client.PostAsJsonAsync("/api/match",
            new MatchRequestDto { GameName = "Test", PlayerNames = names.ToList(), MyPlayerName = me });
        return (await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id;
    }

    private static async Task<List<MyMatchDto>> Matches(HttpClient client) =>
        (await client.GetFromJsonAsync<MyMatchesDto>("/api/account/matches"))!.Matches;
}
