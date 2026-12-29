using Backend.Database;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public class AccountRemoval
{
    private readonly AppDbContext _db;

    public AccountRemoval(AppDbContext db)
    {
        _db = db;
    }

    public async Task Delete(string userId)
    {
        var account = _db.Users.Where(u => u.Id == userId);

        // Logs out all devices first. In PostgreSQL, an account that keeps saving could otherwise delay the removal until it times out.
        var stamp = Guid.NewGuid().ToString();
        await account.ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, stamp).SetProperty(u => u.ConcurrencyStamp, stamp));

        // The database removes the links to matches in the same step, and refuses new ones afterwards. The matches stay.
        await account.ExecuteDeleteAsync();
    }
}
