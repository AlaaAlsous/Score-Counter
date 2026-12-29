using Microsoft.AspNetCore.Identity;

namespace Backend.Database;

public class AppUser : IdentityUser
{
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
