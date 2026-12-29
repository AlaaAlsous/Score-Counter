namespace Shared;

public class RegisterRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? InviteCode { get; set; }
}

public class RegistrationInfoDto
{
    public bool CodeRequired { get; set; }
    public bool Closed { get; set; }
}

public class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class ForgotPasswordRequestDto
{
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class ChangePasswordRequestDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class DeleteAccountRequestDto
{
    public string Password { get; set; } = string.Empty;
}

public class AccountDto
{
    public string Email { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
}

public class StorageDto
{
    public long UsedBytes { get; set; }
    public long LimitBytes { get; set; }
}

public class SessionDto
{
    public AccountDto? Account { get; set; }
}
