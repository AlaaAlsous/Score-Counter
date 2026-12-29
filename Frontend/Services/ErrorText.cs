using System.Text.Json;

namespace Frontend.Services;

public static class ErrorText
{
    // The server sends its messages as JSON strings, but a proxy or LoadingHandler can send plain text.
    public static async Task<string> ReadError(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        try
        {
            var message = JsonSerializer.Deserialize<string>(body);
            if (!string.IsNullOrWhiteSpace(message)) return message;
        }
        catch (JsonException)
        {
            if (body.Length is > 0 and < 200 && !body.StartsWith('<') && !body.StartsWith('{')) return body;
        }
        return "Something went wrong. Try again.";
    }
}
