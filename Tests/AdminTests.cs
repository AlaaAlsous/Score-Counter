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

public class AdminTests : IDisposable
{
    private const string Key = "a-test-key-with-at-least-32-characters";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");
    private readonly int _port = FreePort();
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

        Assert.Equal("""{"settings":{"registration":"open"},"usage":{"accounts":1,"newAccounts":1,"matches":1}}""", status.GetRawText());
    }

    [Theory]
    [InlineData("""{"registration":"sometimes"}""", "invalid_request")]
    [InlineData("""{"registration":null}""", "invalid_request")]
    [InlineData("""{"registration":"closed","aiPerUser":5}""", "unsupported")]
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

    private WebApplicationFactory<Program> NewApp(string key) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.UseSetting("ADMIN_API_KEY", key);
            host.UseSetting("ADMIN_API_PORT", _port.ToString());
            host.ConfigureServices(services =>
                services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={_path}")));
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
}
