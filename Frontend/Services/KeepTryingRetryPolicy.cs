using Microsoft.AspNetCore.SignalR.Client;

namespace Frontend.Services;

public class KeepTryingRetryPolicy : IRetryPolicy
{
    public TimeSpan? NextRetryDelay(RetryContext retryContext) => retryContext.PreviousRetryCount switch
    {
        0 => TimeSpan.Zero,
        1 => TimeSpan.FromSeconds(2),
        _ => TimeSpan.FromSeconds(5)
    };
}
