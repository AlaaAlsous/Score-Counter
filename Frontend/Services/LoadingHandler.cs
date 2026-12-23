using System.Net;

namespace Frontend.Services;

public class LoadingHandler : DelegatingHandler
{
    private readonly LoadingState _loadingState;

    public LoadingHandler(LoadingState loadingState)
    {
        _loadingState = loadingState;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _loadingState.Increment();
        try
        {
            return await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                RequestMessage = request,
                Content = new StringContent("Could not reach the server. Check your connection and try again.")
            };
        }
        finally
        {
            _loadingState.Decrement();
        }
    }
}