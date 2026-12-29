using System.Net.Mail;
using System.Text.RegularExpressions;
using Backend.Database;
using Backend.Hubs;
using Backend.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Shared;

public static class AccountEndpoints
{
    public const string RateLimitPolicy = "account";

    private const string WrongLogin = "Wrong email or password.";
    private const string InvalidLink = "The link is no longer valid. Ask for a new one.";

    // No @ is allowed, so nobody shows an email address by mistake.
    private static readonly Regex UserNamePattern = new(@"^[\p{L}\p{M}\p{N}_.-]+$");

    private static readonly string PasswordLength =
        $"The password must have {AccountLimits.PasswordMinLength} to {AccountLimits.PasswordMaxLength} characters.";

    public static void MapAccountEndpoints(this WebApplication app)
    {
        var account = app.MapGroup("/api/account");
        var limited = account.MapGroup("").RequireRateLimiting(RateLimitPolicy);

        account.MapGet("", async (HttpContext http, UserManager<AppUser> users) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var user = await users.GetUserAsync(http.User);
            return Results.Ok(new SessionDto { Account = user is null ? null : ToDto(user) });
        });

        account.MapGet("/registration", async (HttpContext http, Registration registration) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var mode = await registration.GetMode();
            return Results.Ok(new RegistrationInfoDto
            {
                CodeRequired = mode == RegistrationMode.Code,
                Closed = mode == RegistrationMode.Closed
            });
        });

        limited.MapPost("/register", async (RegisterRequestDto request, Registration registration, SignInManager<AppUser> signIn) =>
        {
            var email = request.Email.Trim();
            var userName = request.UserName.Trim().Normalize();
            if (!IsEmail(email)) return Results.BadRequest("Enter a valid email address.");
            if (userName.Length < AccountLimits.UserNameMinLength || userName.Length > AccountLimits.UserNameMaxLength)
                return Results.BadRequest($"The username must have {AccountLimits.UserNameMinLength} to {AccountLimits.UserNameMaxLength} characters.");
            if (!UserNamePattern.IsMatch(userName))
                return Results.BadRequest("The username can only have letters, digits, dots, hyphens and underscores.");
            if (!IsPassword(request.Password)) return Results.BadRequest(PasswordLength);

            var user = new AppUser { Email = email, UserName = userName };
            try
            {
                var result = await registration.Create(user, request.Password, request.InviteCode);
                if (!result.Succeeded) return Results.BadRequest(Describe(result));
            }
            catch (DbUpdateException)
            {
                // Another request took the email or the username after the check.
                return Results.BadRequest("The email or the username is already taken.");
            }

            await signIn.SignInAsync(user, isPersistent: true);
            return Results.Ok(ToDto(user));
        });

        limited.MapPost("/login", async (LoginRequestDto request, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
        {
            var user = await Find(users, request.Email);
            if (user is null || request.Password.Length > AccountLimits.PasswordMaxLength) return Results.BadRequest(WrongLogin);

            var result = await signIn.PasswordSignInAsync(user, request.Password, isPersistent: true, lockoutOnFailure: true);
            if (result.IsLockedOut) return Results.BadRequest("Too many attempts. Try again in a few minutes.");
            return result.Succeeded ? Results.Ok(ToDto(user)) : Results.BadRequest(WrongLogin);
        });

        account.MapPost("/logout", async (SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.NoContent();
        });

        limited.MapPost("/forgot", async (ForgotPasswordRequestDto request, UserManager<AppUser> users, PasswordResetMailer mailer) =>
        {
            if (!mailer.IsAvailable)
                return Results.Json("Password reset by email is not set up.", statusCode: StatusCodes.Status503ServiceUnavailable);

            var user = await Find(users, request.Email);
            if (user is not null)
                mailer.Send(user.Id, user.Email!, await users.GeneratePasswordResetTokenAsync(user));
            return Results.NoContent();
        });

        limited.MapPost("/reset", async (ResetPasswordRequestDto request, UserManager<AppUser> users) =>
        {
            if (!IsPassword(request.NewPassword)) return Results.BadRequest(PasswordLength);
            var user = await Find(users, request.Email);
            if (user is null) return Results.BadRequest(InvalidLink);

            var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
            if (!result.Succeeded) return Results.BadRequest(InvalidLink);

            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            return Results.NoContent();
        });

        limited.MapPost("/password", async (ChangePasswordRequestDto request, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
        {
            var user = await users.GetUserAsync(http.User);
            if (user is null) return Results.Unauthorized();
            if (!IsPassword(request.NewPassword)) return Results.BadRequest(PasswordLength);

            var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded) return Results.BadRequest(Describe(result));

            await signIn.RefreshSignInAsync(user);
            return Results.NoContent();
        }).RequireAuthorization();

        limited.MapPost("/delete", async (DeleteAccountRequestDto request, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, AccountRemoval removal) =>
        {
            var user = await users.GetUserAsync(http.User);
            if (user is null) return Results.Unauthorized();
            if (!await users.CheckPasswordAsync(user, request.Password)) return Results.BadRequest("Wrong password.");

            await removal.Delete(user.Id);
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        account.MapGet("/matches", (int? skip, HttpContext http, UserManager<AppUser> users, PlayerLinks links) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(links.GetMatches(users.GetUserId(http.User)!, skip ?? 0));
        }).RequireAuthorization();

        account.MapDelete("/matches/{id}", async (string id, HttpContext http, UserManager<AppUser> users, PlayerLinks links, IHubContext<MatchEventHub> hub) =>
        {
            if (!await links.RemoveFromMyMatches(id, users.GetUserId(http.User)!)) return Results.NotFound("The match is not in My matches.");
            await hub.Clients.Group(id).SendAsync("PlayerLinksChanged");
            return Results.NoContent();
        }).RequireAuthorization();

        limited.MapGet("/storage", async (HttpContext http, UserManager<AppUser> users, Storage storage) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new StorageDto
            {
                UsedBytes = (await storage.GetUse()).UsedBy(users.GetUserId(http.User)!),
                LimitBytes = (await storage.GetLimits()).PerUserBytes
            });
        }).RequireAuthorization();
    }

    private static AccountDto ToDto(AppUser user) => new() { Email = user.Email!, UserName = user.UserName! };

    // PostgreSQL cannot search for the null character.
    private static async Task<AppUser?> Find(UserManager<AppUser> users, string email) =>
        IsEmail(email.Trim()) ? await users.FindByEmailAsync(email.Trim()) : null;

    private static bool IsEmail(string email) =>
        !email.Any(char.IsControl) &&
        email.Length <= AccountLimits.EmailLength &&
        MailAddress.TryCreate(email, out var address) &&
        address.Address == email &&
        address.Host.Contains('.');

    private static bool IsPassword(string password) =>
        password.Length is >= AccountLimits.PasswordMinLength and <= AccountLimits.PasswordMaxLength;

    private static string Describe(IdentityResult result) => result.Errors.First().Code switch
    {
        nameof(IdentityErrorDescriber.DuplicateEmail) => "There is already an account with this email.",
        nameof(IdentityErrorDescriber.DuplicateUserName) => "The username is already taken.",
        nameof(IdentityErrorDescriber.PasswordMismatch) => "Wrong password.",
        _ => result.Errors.First().Description
    };
}
