using Backend.Database;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public class Registration
{
    private static readonly IdentityResult Closed =
        IdentityResult.Failed(new IdentityError { Code = "RegistrationClosed", Description = "New accounts are closed right now." });

    private static readonly IdentityResult WrongCode =
        IdentityResult.Failed(new IdentityError { Code = "WrongInviteCode", Description = "The invite code is not correct, or it has already been used." });

    private readonly AppDbContext _db;
    private readonly UserManager<AppUser> _users;

    public Registration(AppDbContext db, UserManager<AppUser> users)
    {
        _db = db;
        _users = users;
    }

    public async Task<string> GetMode() =>
        await _db.AppSettings.Select(s => s.Registration).SingleOrDefaultAsync() ?? RegistrationMode.Open;

    public async Task SetMode(string mode)
    {
        if (await _db.AppSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.Registration, mode)) > 0) return;

        _db.AppSettings.Add(new AppSettings { Registration = mode });
        await _db.SaveChangesAsync();
    }

    public async Task<IdentityResult> Create(AppUser user, string password, string? inviteCode) => await GetMode() switch
    {
        RegistrationMode.Open => await _users.CreateAsync(user, password),
        RegistrationMode.Code => await CreateWithCode(user, password, InviteCode.Hash(inviteCode ?? string.Empty)),
        _ => Closed
    };

    private Task<IdentityResult> CreateWithCode(AppUser user, string password, byte[] codeHash) =>
        _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // The strategy may run this again after a lost connection.
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync();

            // The check and the use are one statement, so two people cannot use the same code.
            var now = DateTime.UtcNow;
            var used = await _db.Invites
                .Where(i => i.CodeHash == codeHash && i.UsedAt == null && i.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, now));
            if (used != 1) return WrongCode;

            var result = await _users.CreateAsync(user, password);
            if (result.Succeeded) await transaction.CommitAsync();
            return result;
        });
}
