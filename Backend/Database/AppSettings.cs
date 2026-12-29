namespace Backend.Database;

public class AppSettings
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;
    public string Registration { get; set; } = RegistrationMode.Open;
}

public static class RegistrationMode
{
    public const string Open = "open";
    public const string Code = "code";
    public const string Closed = "closed";

    public static bool IsValid(string? value) => value is Open or Code or Closed;
}
