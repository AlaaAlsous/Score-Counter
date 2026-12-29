using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Backend.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Shared;
using Xunit;

namespace Tests;

public class AdminTests : IDisposable
{
    private const string Key = "a-test-key-with-at-least-32-characters";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly int _port = FreePort();
    private readonly PauseBeforeSave _pause = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _public;
    private readonly HttpClient _admin;

    public AdminTests()
    {
        _app = NewApp(Key);
        _public = _app.CreateClient();
        _admin = new HttpClient { BaseAddress = new Uri($"http://localhost:{_port}/admin/v1/") };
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
    public async Task WrongKey_IsRefused()
    {
        _admin.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.GetAsync("status")).StatusCode);

        _admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key + "x");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.GetAsync("status")).StatusCode);
    }

    [Fact]
    public async Task PublicPort_HasNoAdminPart()
    {
        _public.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);

        var admin = await _public.GetAsync("/admin/v1/status");
        var unknown = await _public.GetAsync("/no-such-page");

        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await admin.Content.ReadAsStringAsync());
        Assert.Equal(unknown.StatusCode, admin.StatusCode);
    }

    [Fact]
    public void ShortKey_StopsTheStart()
    {
        using var app = NewApp("too short");

        Assert.ThrowsAny<Exception>(() => app.CreateClient());
    }

    [Fact]
    public async Task Status_CountsAccountsAndMatches()
    {
        await _public.PostAsJsonAsync("/api/match", new MatchRequestDto { GameName = "Test" });
        await Register("anna", null);

        var status = await _admin.GetFromJsonAsync<JsonElement>("status");

        Assert.Equal("""{"registration":"open","storagePerUserBytes":52428800,"storageTotalBytes":5368709120}""", status.GetProperty("settings").GetRawText());
        var usage = status.GetProperty("usage");
        Assert.Equal(["accounts", "newAccounts", "storageBytes", "largestUserBytes", "matches"], usage.EnumerateObject().Select(p => p.Name));
        Assert.Equal((1, 1, 1), (usage.GetProperty("accounts").GetInt32(), usage.GetProperty("newAccounts").GetInt32(), usage.GetProperty("matches").GetInt32()));
        Assert.InRange(usage.GetProperty("storageBytes").GetInt64(), 100, 400);
        Assert.Equal(0, usage.GetProperty("largestUserBytes").GetInt64());
    }

    [Theory]
    [InlineData("""{"registration":"sometimes"}""", "invalid_request")]
    [InlineData("""{"registration":null}""", "invalid_request")]
    [InlineData("""{"registration":"closed","aiPerUser":5}""", "unsupported")]
    [InlineData("""{"registration":"closed","storagePerUserBytes":0}""", "invalid_request")]
    [InlineData("""{"registration":"closed","storagePerUserBytes":1.5}""", "invalid_request")]
    [InlineData("""{"registration":"closed","storageTotalBytes":"5"}""", "invalid_request")]
    [InlineData("""{"registration":"closed","storageTotalBytes":99999999999999999999}""", "invalid_request")]
    [InlineData("""{"registration":"closed","storagePerUserBytes":5368709121}""", "invalid_request")]
    [InlineData("""{"registration":"closed","storageTotalBytes":52428799}""", "invalid_request")]
    [InlineData("[]", "invalid_request")]
    [InlineData("not json", "invalid_request")]
    public async Task Settings_RefusesInvalidChangesAndSavesNothing(string body, string error)
    {
        var response = await _admin.PatchAsync("settings", new StringContent(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.OK, await Register("anna", null));
    }

    [Fact]
    public async Task Closed_StopsNewAccountsButNotLogin()
    {
        await Register("anna", null);
        await SetMode("closed");

        Assert.Equal(HttpStatusCode.BadRequest, await Register("bosse", null));
        Assert.True((await _public.GetFromJsonAsync<RegistrationInfoDto>("/api/account/registration"))!.Closed);
        var login = await _public.PostAsJsonAsync("/api/account/login", new LoginRequestDto { Email = "anna@example.com", Password = "a long password" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Invite_WorksOnceAndATakenEmailDoesNotUseIt()
    {
        await Register("anna", null);
        await SetMode("code");
        var code = await NewInvite("Bosse");

        Assert.Equal(HttpStatusCode.BadRequest, await Register("bosse", null));
        Assert.Equal(HttpStatusCode.BadRequest, await Register("bosse", "ABCDE-FGHJK-LMNPQ-RSTUV"));
        Assert.Equal(HttpStatusCode.BadRequest, await Register("anna", code));
        Assert.Equal(HttpStatusCode.OK, await Register("bosse", code.ToLowerInvariant().Replace('-', ' ')));
        Assert.Equal(HttpStatusCode.BadRequest, await Register("cilla", code));

        var invite = Assert.Single((await _admin.GetFromJsonAsync<JsonElement>("invites")).EnumerateArray());
        Assert.Equal("Bosse", invite.GetProperty("note").GetString());
        Assert.EndsWith("Z", invite.GetProperty("usedAt").GetString());
        Assert.DoesNotContain(code, invite.GetRawText());
    }

    [Fact]
    public async Task Invite_CannotBeUsedByTwoAtTheSameTime()
    {
        await SetMode("code");
        var code = await NewInvite("");

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Register($"player{i}", code)));

        Assert.Single(results, r => r == HttpStatusCode.OK);
    }

    [Fact]
    public async Task Invite_StopsWorkingWhenRemovedOrTooOld()
    {
        await SetMode("code");
        var removed = await NewInvite("removed");
        var id = (await _admin.GetFromJsonAsync<JsonElement>("invites"))[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"invites/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"invites/{id}")).StatusCode);

        var old = await NewInvite("old");
        using (var scope = _app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Invites
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));

        Assert.Equal(HttpStatusCode.BadRequest, await Register("anna", removed));
        Assert.Equal(HttpStatusCode.BadRequest, await Register("anna", old));
    }

    [Fact]
    public async Task Invite_RefusesATooLongNote()
    {
        var response = await _admin.PostAsJsonAsync("invites", new { note = new string('x', 61) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Accounts_ShowEmailAndTimeOnly_NewestFirst()
    {
        Assert.Equal("[]", await _admin.GetStringAsync("accounts"));
        await NewAccount("anna");
        await NewAccount("bosse");

        var accounts = (await _admin.GetFromJsonAsync<JsonElement>("accounts")).EnumerateArray().ToList();

        Assert.Equal(["bosse@example.com", "anna@example.com"], accounts.Select(a => a.GetProperty("name").GetString()!));
        Assert.Equal(["id", "name", "createdAt", "storageBytes"], accounts[0].EnumerateObject().Select(p => p.Name));
        Assert.EndsWith("Z", accounts[0].GetProperty("createdAt").GetString());
        Assert.Equal(0, accounts[0].GetProperty("storageBytes").GetInt64());
    }

    [Fact]
    public async Task DeleteAccount_LogsOutAllDevicesAndKeepsTheMatchesForTheOthers()
    {
        var (anna, annaId) = await NewAccount("anna");
        var (bosse, bosseId) = await NewAccount("bosse");
        var otherDevice = _app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await Login(otherDevice, "anna")).StatusCode);
        var shared = await NewMatch(anna, "anna", onlyOwnerEdits: true);
        await NewMatch(bosse, "bosse", onlyOwnerEdits: true);
        var bossePlayer = (await bosse.GetFromJsonAsync<GameMatch>($"/api/match/{shared}"))!.Players.Single(p => p.Name == "bosse");
        Assert.Equal(HttpStatusCode.NoContent, (await bosse.PostAsync($"/api/match/{shared}/player/{bossePlayer.Id}/claim", null)).StatusCode);
        Assert.Equal((1, 1, 1), await CountRows(annaId));

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"accounts/{annaId}")).StatusCode);

        Assert.Equal((0, 0, 0), await CountRows(annaId));
        Assert.Equal((1, 2, 1), await CountRows(bosseId));
        foreach (var device in new[] { anna, otherDevice })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/account/matches")).StatusCode);
            Assert.Null((await device.GetFromJsonAsync<SessionDto>("/api/account"))!.Account);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Login(_app.CreateClient(), "anna")).StatusCode);
        Assert.Equal(2, (await bosse.GetFromJsonAsync<MyMatchesDto>("/api/account/matches"))!.Matches.Count);
        var match = (await bosse.GetFromJsonAsync<GameMatch>($"/api/match/{shared}"))!;
        Assert.Equal((2, true, false), (match.Players.Count, match.CanEdit, match.OnlyOwnerEdits));
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"accounts/{annaId}")).StatusCode);
    }

    [Fact]
    public async Task Accounts_WithTheWrongKey_AreRefused()
    {
        var (_, id) = await NewAccount("anna");
        _admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key + "x");

        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.GetAsync("accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.DeleteAsync($"accounts/{id}")).StatusCode);
        Assert.Equal((1, 0, 0), await CountRows(id));
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("42")]
    [InlineData("anna@example.com")]
    [InlineData("%25")]
    public async Task DeleteAccount_WithUnknownId_ChangesNothing(string id)
    {
        var (anna, _) = await NewAccount("anna");

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"accounts/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await anna.GetAsync("/api/account/matches")).StatusCode);
    }

    [Fact]
    public async Task DeletedAccount_WithTheSameNameAgain_StartsEmptyAndIsClosedToTheOldLogin()
    {
        var (old, oldId) = await NewAccount("anna");
        await NewMatch(old, "anna", onlyOwnerEdits: true);
        var resetToken = await NewResetToken("anna");
        await _admin.DeleteAsync($"accounts/{oldId}");

        var (created, newId) = await NewAccount("anna");

        Assert.NotEqual(oldId, newId);
        Assert.Empty((await created.GetFromJsonAsync<MyMatchesDto>("/api/account/matches"))!.Matches);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/account/matches")).StatusCode);
        var reset = new ResetPasswordRequestDto { Email = "anna@example.com", Token = resetToken, NewPassword = "another password" };
        Assert.Equal(HttpStatusCode.BadRequest, (await old.PostAsJsonAsync("/api/account/reset", reset)).StatusCode);
        Assert.Equal((1, 0, 0), await CountRows(newId));
    }

    [Theory]
    [InlineData("claim", HttpStatusCode.Conflict)]
    [InlineData("join", HttpStatusCode.Conflict)]
    [InlineData("protected match", HttpStatusCode.InternalServerError)]
    [InlineData("password", HttpStatusCode.BadRequest)]
    public async Task DeleteAccount_DuringARequest_SavesNothingForTheAccount(string kind, HttpStatusCode expected)
    {
        var (anna, id) = await NewAccount("anna");
        var matchId = await NewMatch(_app.CreateClient(), null);
        var player = (await anna.GetFromJsonAsync<GameMatch>($"/api/match/{matchId}"))!.Players[0];
        _pause.Start(kind switch
        {
            "protected match" => typeof(MatchOwner),
            "password" => typeof(AppUser),
            _ => typeof(PlayerLink)
        });

        var request = Task.Run(() => kind switch
        {
            "claim" => anna.PostAsync($"/api/match/{matchId}/player/{player.Id}/claim", null),
            "join" => anna.PostAsync($"/api/match/{matchId}/join", null),
            "password" => anna.PostAsJsonAsync("/api/account/password", new ChangePasswordRequestDto { CurrentPassword = "a long password", NewPassword = "another password" }),
            _ => anna.PostAsJsonAsync("/api/match", new MatchRequestDto { GameName = "Test", PlayerNames = ["anna"], OnlyOwnerEdits = true })
        });
        try
        {
            await _pause.Reached.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"accounts/{id}")).StatusCode);
        }
        finally
        {
            _pause.Release();
        }

        Assert.Equal(expected, (await request).StatusCode);
        Assert.Equal((0, 0, 0), await CountRows(id));
        Assert.Equal(1, (await _admin.GetFromJsonAsync<JsonElement>("status")).GetProperty("usage").GetProperty("matches").GetInt32());
        Assert.Equal(["Cia", "bosse"], (await anna.GetFromJsonAsync<GameMatch>($"/api/match/{matchId}"))!.Players.Select(p => p.Name));
    }

    private WebApplicationFactory<Program> NewApp(string key) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.UseSetting("ADMIN_API_KEY", key);
            host.UseSetting("ADMIN_API_PORT", _port.ToString());
            host.ConfigureServices(services =>
                services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={_path}").AddInterceptors(_pause)));
        });

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private async Task SetMode(string mode) =>
        (await _admin.PatchAsJsonAsync("settings", new { registration = mode })).EnsureSuccessStatusCode();

    private async Task<string> NewInvite(string note)
    {
        var response = await _admin.PostAsJsonAsync("invites", new { note });
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
    }

    private async Task<HttpStatusCode> Register(string userName, string? code)
    {
        var response = await _app.CreateClient().PostAsJsonAsync("/api/account/register",
            new RegisterRequestDto { Email = $"{userName}@example.com", UserName = userName, Password = "a long password", InviteCode = code });
        return response.StatusCode;
    }

    private async Task<(HttpClient Client, string Id)> NewAccount(string userName)
    {
        Assert.Equal(HttpStatusCode.OK, await Register(userName, null));
        var client = _app.CreateClient();
        await Login(client, userName);
        return (client, await Query(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync()));
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string userName) =>
        client.PostAsJsonAsync("/api/account/login", new LoginRequestDto { Email = $"{userName}@example.com", Password = "a long password" });

    private static async Task<string> NewMatch(HttpClient client, string? me, bool onlyOwnerEdits = false)
    {
        var response = await client.PostAsJsonAsync("/api/match", new MatchRequestDto
        {
            GameName = "Test",
            PlayerNames = [me is null or "bosse" ? "Cia" : me, "bosse"],
            MyPlayerName = me,
            OnlyOwnerEdits = onlyOwnerEdits
        });
        return (await response.Content.ReadFromJsonAsync<MatchResponseDto>())!.Id;
    }

    private async Task<string> NewResetToken(string userName)
    {
        using var scope = _app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return await users.GeneratePasswordResetTokenAsync((await users.FindByNameAsync(userName))!);
    }

    private Task<(int Users, int Links, int Owned)> CountRows(string id) => Query(async db => (
        await db.Users.CountAsync(u => u.Id == id),
        await db.PlayerLinks.CountAsync(l => l.UserId == id),
        await db.MatchOwners.CountAsync(o => o.UserId == id)));

    private async Task<T> Query<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _app.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private class PauseBeforeSave : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Type? _entity;

        public Task Reached => _reached.Task;

        public void Start(Type entity) => _entity = entity;

        public void Release() => _released.TrySetResult();

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Wait(eventData).GetAwaiter().GetResult();
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await Wait(eventData);
            return result;
        }

        private Task Wait(DbContextEventData eventData)
        {
            if (_entity is null || !eventData.Context!.ChangeTracker.Entries().Any(e => e.State != EntityState.Unchanged && e.Entity.GetType() == _entity))
                return Task.CompletedTask;
            _reached.TrySetResult();
            return _released.Task;
        }
    }
}
