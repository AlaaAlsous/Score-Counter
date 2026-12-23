using System.Text.Json;
using Microsoft.JSInterop;
using Shared;

namespace Frontend.Services;

public record RecentMatch(string Id, string GameName, DateTime OpenedAt);

public class RecentMatches
{
    private const string StorageKey = "recentMatches";
    private const int MaxMatches = 5;
    private readonly IJSRuntime _js;

    public RecentMatches(IJSRuntime js)
    {
        _js = js;
    }

    public async Task<List<RecentMatch>> GetAll()
    {
        try
        {
            var json = await _js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<RecentMatch>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public async Task Add(GameMatch match)
    {
        var others = (await GetAll()).Where(m => m.Id != match.Id);
        await Save(others.Prepend(new RecentMatch(match.Id, match.GameName, DateTime.UtcNow)).Take(MaxMatches));
    }

    public async Task Remove(string id) =>
        await Save((await GetAll()).Where(m => m.Id != id));

    private async Task Save(IEnumerable<RecentMatch> matches)
    {
        try
        {
            await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(matches));
        }
        catch { }
    }
}
