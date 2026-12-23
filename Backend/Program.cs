using Backend.Services;
using Shared;
using Backend.Database;
using Microsoft.EntityFrameworkCore;
using Azure.Security.KeyVault.Secrets;
using Azure.Identity;
using Backend.Hubs;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});
builder.Services.AddScoped<MatchStore>();
builder.Services.AddSignalR();

if (builder.Environment.IsDevelopment())
{
    Console.WriteLine("Using local db");
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseSqlite("Data Source=scorecounter.db"));
}
else if (Environment.GetEnvironmentVariable("DATABASE_URL") is { } databaseUrl && !string.IsNullOrWhiteSpace(databaseUrl))
{
    var connectionString = PostgresConnection.FromUrl(databaseUrl);
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseNpgsql(connectionString, npgsqlOptions =>
            npgsqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorCodesToAdd: null)));
}
else
{
    var connectionString = Environment.GetEnvironmentVariable("SqlScoreCounterConnectionString");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        var keyVaultUri = "https://KV-ScoreCounter.vault.azure.net";
        var client = new SecretClient(new Uri(keyVaultUri), new DefaultAzureCredential());
        var secret = await client.GetSecretAsync("SqlScoreCounterConnectionString");
        connectionString = secret.Value.Value;
    }
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseSqlServer(connectionString, sqlOptions =>
        {
            sqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorNumbersToAdd: null);
        }));
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var retries = 0;
    while (retries < 5)
    {
        try
        {
            db.Database.EnsureCreated();
            break;
        }
        catch
        {
            retries++;
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }
}

// Browsers and Cloudflare must ask for changes, or they keep showing old files after a deploy.
var staticFiles = new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache"
};

app.UseBlazorFrameworkFiles();
app.UseStaticFiles(staticFiles);
app.UseCors();
app.MapMatchEndpoints();
app.MapHub<MatchEventHub>("/matchevents");
app.MapFallbackToFile("index.html", staticFiles);

app.Run();