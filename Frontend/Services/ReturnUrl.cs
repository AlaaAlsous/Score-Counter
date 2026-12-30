namespace Frontend.Services;

public static class ReturnUrl
{
    // Only paths in this app, so a link can not send someone to another site after the login.
    // Browsers remove tabs and line breaks from an address, which turns /<tab>/site into //site.
    public static string Safe(string? url) =>
        url is not null
        && url.StartsWith('/')
        && !url.StartsWith("//", StringComparison.Ordinal)
        && !url.Contains('\\')
        && !url.Any(char.IsControl) ? url : "/";

    public static string Query(string? url) =>
        Safe(url) == "/" ? string.Empty : $"?returnUrl={Uri.EscapeDataString(url!)}";
}
