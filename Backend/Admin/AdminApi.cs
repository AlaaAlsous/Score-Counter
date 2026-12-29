using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backend.Admin;

// A server of its own inside the app, on a port that the internet cannot reach. App Admin uses it.
public class AdminApi : IHostedService
{
    public const int DefaultPort = 8090;
    public const int MinKeyLength = 32;

    private const int MaxBodyBytes = 16 * 1024;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILoggerFactory _loggerFactory;
    private WebApplication? _server;

    public AdminApi(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _loggerFactory = loggerFactory;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var key = _configuration["ADMIN_API_KEY"]?.Trim();
        if (string.IsNullOrEmpty(key)) return;
        if (key.Length < MinKeyLength)
            throw new InvalidOperationException($"ADMIN_API_KEY must be at least {MinKeyLength} characters.");

        _server = Build(key, _configuration.GetValue("ADMIN_API_PORT", DefaultPort));
        await _server.StartAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_server is null) return;
        await _server.StopAsync(cancellationToken);
        await _server.DisposeAsync();
    }

    private WebApplication Build(string key, int port)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = MaxBodyBytes;
            options.ListenAnyIP(port);
        });
        builder.Services.AddRoutingCore();
        builder.Services.AddSingleton(_loggerFactory);
        builder.Services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new UtcDateTimeConverter()));
        builder.Services.AddScoped(_ => _scopeFactory.CreateScope());
        builder.Services.AddScoped(services =>
            services.GetRequiredService<IServiceScope>().ServiceProvider.GetRequiredService<AdminService>());

        var server = builder.Build();
        var expectedHash = Hash($"Bearer {key}");
        server.Use(async (context, next) =>
        {
            if (!CryptographicOperations.FixedTimeEquals(Hash(context.Request.Headers.Authorization.ToString()), expectedHash))
            {
                await Error("wrong_key", StatusCodes.Status401Unauthorized).ExecuteAsync(context);
                return;
            }

            await next(context);
        });
        server.UseRouting();
        MapEndpoints(server.MapGroup("/admin/v1"));
        return server;
    }

    private static void MapEndpoints(RouteGroupBuilder api)
    {
        api.MapGet("/status", async (AdminService admin) => Results.Ok(await admin.GetStatus()));

        api.MapPatch("/settings", async (HttpRequest request, AdminService admin) =>
        {
            if (await Read(request) is not { } changes) return Error(AdminService.InvalidError);
            var (settings, error) = await admin.ChangeSettings(changes);
            return error is null ? Results.Ok(settings) : Error(error);
        });

        api.MapGet("/invites", async (AdminService admin) => Results.Ok(await admin.GetInvites()));

        api.MapPost("/invites", async (HttpRequest request, AdminService admin) =>
            await Read(request) is { } body && await admin.CreateInvite(body) is { } created
                ? Results.Ok(created)
                : Error(AdminService.InvalidError));

        api.MapDelete("/invites/{id:guid}", async (Guid id, AdminService admin) =>
        {
            await admin.DeleteInvite(id);
            return Results.NoContent();
        });

        api.MapGet("/accounts", async (AdminService admin) => Results.Ok(await admin.GetAccounts()));

        api.MapDelete("/accounts/{id}", async (string id, AdminService admin) =>
        {
            await admin.DeleteAccount(id);
            return Results.NoContent();
        });
    }

    private static async Task<JsonElement?> Read(HttpRequest request)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
        catch (BadHttpRequestException)
        {
            return null;
        }
    }

    private static IResult Error(string error, int statusCode = StatusCodes.Status400BadRequest) =>
        Results.Json(new { error }, statusCode: statusCode);

    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    // SQLite does not remember that the times are in UTC.
    private class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDateTime().ToUniversalTime();

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
