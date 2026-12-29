using Backend.Admin;
using Backend.Services;
using Shared;
using Backend.Database;
using Microsoft.EntityFrameworkCore;
using Azure.Security.KeyVault.Secrets;
using Azure.Identity;
using Backend.Hubs;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.RespectNullableAnnotations = true);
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
builder.Services.AddScoped<PlayerLinks>();
builder.Services.AddScoped<Registration>();
builder.Services.AddSingleton<StorageMeter>();
builder.Services.AddScoped<Storage>();
builder.Services.AddScoped<AccountRemoval>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddHostedService<AdminApi>();
builder.Services.AddHostedService<MatchCleanup>();
builder.Services.AddSignalR();

builder.Services.AddMemoryCache();
builder.Services.Configure<MailSettings>(builder.Configuration.GetSection("Smtp"));
builder.Services.AddSingleton<PasswordResetMailer>();

// Kept in the database, or every deploy would log everyone out.
builder.Services.AddDataProtection().SetApplicationName("ScoreCounter").PersistKeysToDbContext<AppDbContext>();

builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.User.AllowedUserNameCharacters = string.Empty;
        options.Password.RequiredLength = AccountLimits.PasswordMinLength;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 10;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(1));

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "scorecounter";
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromDays(30);
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };

    // Checked in every request, so a removed account or a changed password logs out the other devices at once.
    options.Events.OnValidatePrincipal = async context =>
    {
        var signIn = context.HttpContext.RequestServices.GetRequiredService<SignInManager<AppUser>>();
        if (await signIn.ValidateSecurityStampAsync(context.Principal) is not null) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    };
});
builder.Services.AddAuthorization();

var clientIpHeader = builder.Configuration["ClientIpHeader"];
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        var message = policy == MatchEndpoints.NewMatchPolicy
            ? $"You can create {MatchLimits.NewMatchesPerDay} matches a day. Try again tomorrow."
            : "Too many attempts. Try again in a minute.";
        await context.HttpContext.Response.WriteAsJsonAsync(message, cancellationToken);
    };
    options.AddPolicy(AccountEndpoints.RateLimitPolicy, http => Limit(ClientIp(http), 20, TimeSpan.FromMinutes(1)));
    options.AddPolicy(MatchEndpoints.ChangePolicy, http => Limit(ClientIp(http), MatchLimits.ChangesPerMinute, TimeSpan.FromMinutes(1)));
    options.AddPolicy(MatchEndpoints.NewMatchPolicy, http =>
        Limit(http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ClientIp(http), MatchLimits.NewMatchesPerDay, TimeSpan.FromDays(1)));
});

string ClientIp(HttpContext http)
{
    var fromProxy = string.IsNullOrWhiteSpace(clientIpHeader) ? null : http.Request.Headers[clientIpHeader].FirstOrDefault();
    return fromProxy ?? http.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
}

static RateLimitPartition<string> Limit(string key, int permits, TimeSpan window) =>
    RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window });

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
    while (true)
    {
        try
        {
            DatabaseSetup.CreateMissingTables(db);
            break;
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Could not prepare the database");
            retries++;
            if (retries == 5) throw;
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }
}

// Browsers and proxies must ask for changes, or they keep showing old files after a deploy.
var staticFiles = new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache"
};

app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "same-origin";
    return next(context);
});
app.UseBlazorFrameworkFiles();
app.UseStaticFiles(staticFiles);
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapMatchEndpoints();
app.MapMatchLinkEndpoints();
app.MapAccountEndpoints();
app.MapHub<MatchEventHub>("/matchevents");
app.MapFallback("/api/{**path}", () => Results.NotFound("Not found."));
app.MapFallbackToFile("index.html", staticFiles);

app.Run();