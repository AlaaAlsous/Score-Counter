using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Backend.Services;

public class PasswordResetMailer
{
    private static readonly TimeSpan MailInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);

    private readonly MailSettings _settings;
    private readonly string _publicUrl;
    private readonly bool _showLinkInLog;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PasswordResetMailer> _logger;

    public PasswordResetMailer(IOptions<MailSettings> settings, IConfiguration config, IWebHostEnvironment environment,
        IMemoryCache cache, ILogger<PasswordResetMailer> logger)
    {
        _settings = settings.Value;
        _publicUrl = (config["PublicUrl"] ?? string.Empty).TrimEnd('/');
        _showLinkInLog = environment.IsDevelopment() && !HasSmtp;
        _cache = cache;
        _logger = logger;
    }

    public bool IsAvailable => _publicUrl.Length > 0 && (HasSmtp || _showLinkInLog);

    private bool HasSmtp => _settings.Host.Length > 0 && _settings.UserName.Length > 0 && _settings.Password.Length > 0;

    // Sends in the background, so the response time does not reveal whether the account exists.
    public void Send(string userId, string email, string token)
    {
        var cacheKey = $"password-reset:{userId}";
        if (_cache.TryGetValue(cacheKey, out _)) return;

        _cache.Set(cacheKey, true, MailInterval);
        _ = SendInBackground(email, token, cacheKey);
    }

    private async Task SendInBackground(string email, string token, string cacheKey)
    {
        // Browsers never send the part after # to a server, so the token does not end up in any log.
        var link = $"{_publicUrl}/reset-password#email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";

        if (_showLinkInLog)
        {
            _logger.LogInformation("Email is not set up. Password reset link: {Link}", link);
            return;
        }

        try
        {
            using var client = new SmtpClient(_settings.Host, _settings.Port)
            {
                EnableSsl = _settings.EnableSsl,
                Credentials = new NetworkCredential(_settings.UserName, _settings.Password)
            };

            var from = _settings.From.Length > 0 ? _settings.From : _settings.UserName;
            using var message = new MailMessage(new MailAddress(from, "Score Counter"), new MailAddress(email))
            {
                Subject = "Reset your Score Counter password",
                Body = $"""
                    Someone asked to reset the password for your Score Counter account.

                    Choose a new password here:
                    {link}

                    The link works once and for one hour. If you did not ask for this, ignore this email.
                    """
            };

            using var timeout = new CancellationTokenSource(SendTimeout);
            await client.SendMailAsync(message, timeout.Token);
        }
        catch (Exception ex)
        {
            _cache.Remove(cacheKey);
            _logger.LogError(ex, "Could not send the password reset email");
        }
    }
}
