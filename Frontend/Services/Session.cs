using System.Net;
using System.Net.Http.Json;
using Shared;

namespace Frontend.Services;

public class Session
{
    private readonly HttpClient _http;
    private Task? _loading;

    public Session(HttpClient http)
    {
        _http = http;
    }

    public AccountDto? Account { get; private set; }

    public bool IsLoggedIn => Account is not null;

    public event Action? OnChanged;

    public Task EnsureLoaded() => _loading ??= Load();

    public Task<string?> Login(LoginRequestDto request) => Enter("api/account/login", request);

    public Task<string?> Register(RegisterRequestDto request) => Enter("api/account/register", request);

    public async Task<string?> Logout()
    {
        var response = await _http.PostAsync("api/account/logout", null);
        if (!response.IsSuccessStatusCode) return await response.ReadError();
        Set(null);
        return null;
    }

    public async Task<string?> Delete(string password)
    {
        var response = await _http.PostAsJsonAsync("api/account/delete", new DeleteAccountRequestDto { Password = password });
        if (response.StatusCode == HttpStatusCode.Unauthorized) Expired();
        if (!response.IsSuccessStatusCode) return await response.ReadError();
        Set(null);
        return null;
    }

    public void Expired() => Set(null);

    private async Task Load()
    {
        try
        {
            var session = await _http.GetFromJsonAsync<SessionDto>("api/account");
            Set(session?.Account);
        }
        catch (HttpRequestException)
        {
            // Playing as a guest must work anyway. The next page tries again.
            _loading = null;
        }
    }

    private async Task<string?> Enter<T>(string url, T request)
    {
        var response = await _http.PostAsJsonAsync(url, request);
        if (!response.IsSuccessStatusCode) return await response.ReadError();
        Set(await response.Content.ReadFromJsonAsync<AccountDto>());
        return null;
    }

    private void Set(AccountDto? account)
    {
        Account = account;
        OnChanged?.Invoke();
    }
}
