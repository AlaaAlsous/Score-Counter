namespace Frontend.Services;

public static class ReturnUrl
{
    // Only paths in this app, so a link can not send someone to another site after the login.
    public static string Safe(string? url) =>
        url is not null && url.StartsWith('/') && !url.StartsWith("//") && !url.Contains('\\') ? url : "/";

    public static string Query(string? url) =>
        Safe(url) == "/" ? string.Empty : $"?returnUrl={Uri.EscapeDataString(url!)}";
}
