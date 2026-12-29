using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Backend.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared;
using Xunit;

namespace Tests;

public class StorageTests : IDisposable
{
    private const string Key = "a-test-key-with-at-least-32-characters";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _guest;
    private readonly HttpClient _admin;

    public StorageTests()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.UseSetting("ADMIN_API_KEY", Key);
            host.UseSetting("ADMIN_API_PORT", port.ToString());
            host.ConfigureServices(services =>
                services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={_path}")));
        });
        _guest = _app.CreateClient();
        _admin = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/admin/v1/") };
        _admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
    }

    public void Dispose()
    {
        _admin.Dispose();
        _app.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public async Task FullAccount_CanReadUndoAndEndButNotSaveMore()
    {
        var anna = await Register("anna");
        var match = await Create(anna, "anna");
        Assert.Equal(HttpStatusCode.OK, (await Score(anna, match)).StatusCode);
        await SetLimits(perUser: 1);

        foreach (var response in new[]
        {
            await Score(anna, match),
            await anna.PostAsync($"/api/match/{match.Id}/player?playerName=New", null),
            await anna.PutAsync($"/api/match/{match.Id}/player/{match.Players[1].Id}/name?newName=New", null),
            await anna.PostAsync($"/api/match/{match.Id}/reset", null),
            await anna.PostAsync($"/api/match/{match.Id}/clone", null),
            await TryCreate(anna, null)
        })
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Contains("Your storage is full", await response.Content.ReadAsStringAsync());
        }

        var entry = Assert.Single((await anna.GetFromJsonAsync<List<ScoreEntry>>($"/api/match/{match.Id}/history"))!);
        Assert.Equal(HttpStatusCode.OK, (await anna.PostAsync($"/api/match/{match.Id}/history/{entry.Id}/undo", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anna.PostAsync($"/api/match/{match.Id}/finish", null)).StatusCode);
    }

    [Fact]
    public async Task FullAccount_DoesNotStopTheOthersInTheMatch()
    {
        var anna = await Register("anna");
        var bosse = await Register("bosse");
        var match = await Create(anna, "anna");
        await SetLimits(perUser: 1);

        Assert.Equal(HttpStatusCode.OK, (await Score(_guest, match)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Score(bosse, match)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Score(anna, match)).StatusCode);
    }

    [Fact]
    public async Task FullApp_StopsEveryone()
    {
        var match = await Create(_guest, null);
        await SetLimits(perUser: 1, total: 1);

        foreach (var response in new[] { await Score(_guest, match), await TryCreate(_guest, null), await TryCreate(await Register("anna"), null) })
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Contains("The app's storage is full", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(match.Id, (await Load(match.Id)).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingAMatch_FreesSpaceAndKeepsItForTheOthers(bool onlyOwnerEdits)
    {
        var anna = await Register("anna");
        var bosse = await Register("bosse");
        var match = await Create(anna, "anna", onlyOwnerEdits);
        await bosse.PostAsync($"/api/match/{match.Id}/player/{match.Players[1].Id}/claim", null);
        var used = (await Storage(anna)).UsedBytes;
        Assert.Equal(used, (await Storage(bosse)).UsedBytes);
        await SetLimits(perUser: used);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await TryCreate(anna, null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _guest.DeleteAsync($"/api/account/matches/{match.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"/api/account/matches/{match.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.DeleteAsync($"/api/account/matches/{match.Id}")).StatusCode);

        Assert.Equal(0, (await Storage(anna)).UsedBytes);
        Assert.Equal(HttpStatusCode.Created, (await TryCreate(anna, null)).StatusCode);
        Assert.Empty((await anna.GetFromJsonAsync<MyMatchesDto>("/api/account/matches"))!.Matches);
        Assert.Single((await bosse.GetFromJsonAsync<MyMatchesDto>("/api/account/matches"))!.Matches);
        Assert.True((await Load(match.Id)).CanEdit);
    }

    [Fact]
    public async Task Use_CountsEverythingInTheMatchOnceForItsOwner()
    {
        var anna = await Register("anna");
        var match = await Create(anna, "anna", onlyOwnerEdits: true);
        var before = (await Storage(anna)).UsedBytes;
        for (var i = 0; i < 10; i++) await Score(anna, match);

        var after = (await Storage(anna)).UsedBytes;
        Assert.InRange(after - before, 1500, 2000);

        var status = await _admin.GetFromJsonAsync<JsonElement>("status");
        Assert.Equal(after, status.GetProperty("usage").GetProperty("storageBytes").GetInt64());
        Assert.Equal(after, status.GetProperty("usage").GetProperty("largestUserBytes").GetInt64());
        var account = Assert.Single((await _admin.GetFromJsonAsync<JsonElement>("accounts")).EnumerateArray());
        Assert.Equal(after, account.GetProperty("storageBytes").GetInt64());
    }

    [Fact]
    public async Task Limits_AreSavedOneAtATimeAndKeepTheRest()
    {
        await _admin.PatchAsync("settings", JsonContent.Create(new { registration = "code", storagePerUserBytes = 2000 }));
        var response = await _admin.PatchAsync("settings", JsonContent.Create(new { storageTotalBytes = 3000 }));

        Assert.Equal("""{"registration":"code","storagePerUserBytes":2000,"storageTotalBytes":3000}""", await response.Content.ReadAsStringAsync());
    }

    private async Task SetLimits(long perUser, long total = 5_000_000)
    {
        var response = await _admin.PatchAsync("settings", JsonContent.Create(new { storagePerUserBytes = perUser, storageTotalBytes = total }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _admin.GetAsync("status");
    }

    private async Task<HttpClient> Register(string userName)
    {
        var client = _app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/account/register",
            new RegisterRequestDto { Email = $"{userName}@example.com", UserName = userName, Password = "a long password" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static Task<HttpResponseMessage> TryCreate(HttpClient client, string? me, bool onlyOwnerEdits = false) =>
        client.PostAsJsonAsync("/api/match", new MatchRequestDto
        {
            GameName = "Test",
            PlayerNames = [me ?? "Cia", "Di"],
            MyPlayerName = me,
            OnlyOwnerEdits = onlyOwnerEdits
        });

    private async Task<GameMatch> Create(HttpClient client, string? me, bool onlyOwnerEdits = false)
    {
        var response = await TryCreate(client, me, onlyOwnerEdits);
        return await Load((await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id);
    }

    private async Task<GameMatch> Load(string id) => (await _guest.GetFromJsonAsync<GameMatch>($"/api/match/{id}"))!;

    private static Task<HttpResponseMessage> Score(HttpClient client, GameMatch match) =>
        client.PutAsync($"/api/match/{match.Id}/player/{match.Players[0].Id}/score?amount=1&operation=increase", null);

    private static async Task<StorageDto> Storage(HttpClient client) =>
        (await client.GetFromJsonAsync<StorageDto>("/api/account/storage"))!;
}
