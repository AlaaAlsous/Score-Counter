namespace Backend.Admin;

// The format is described in docs/admin-api.md in App Admin.

public record AdminSettings(string Registration, long StoragePerUserBytes, long StorageTotalBytes);

public record AdminUsage(int Accounts, int NewAccounts, long StorageBytes, long LargestUserBytes, int Matches);

public record AdminStatus(AdminSettings Settings, AdminUsage Usage);

public record AdminInvite(Guid Id, string Note, DateTime CreatedAt, DateTime ExpiresAt, DateTime? UsedAt);

public record AdminInviteCreated(string Code, DateTime ExpiresAt);

public record AdminAccount(string Id, string Name, DateTime CreatedAt, long StorageBytes);
