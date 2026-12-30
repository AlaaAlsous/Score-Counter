using System.Net;
using System.Net.Http.Json;
using Frontend.Services;
using Shared;
using Xunit;

namespace Tests;

public class SessionTests
{
    [Theory]
    [InlineData(HttpStatusCode.NoContent, false, false)]
    [InlineData(HttpStatusCode.Unauthorized, true, false)]
    [InlineData(HttpStatusCode.BadRequest, true, true)]
    [InlineData(HttpStatusCode.InternalServerError, true, true)]
    public async Task Delete_LogsOutOnlyWhenTheAccountOrTheSessionIsGone(HttpStatusCode status, bool hasError, bool isLoggedIn)
    {
        using var http = new HttpClient(new FakeServer(status)) { BaseAddress = new Uri("http://localhost") };
        var session = new Session(http);
        await session.Login(new LoginRequestDto());
        Assert.True(session.IsLoggedIn);

        var error = await session.Delete("a long password");

        Assert.Equal(hasError, error is not null);
        Assert.Equal(isLoggedIn, session.IsLoggedIn);
    }

    private class FakeServer : HttpMessageHandler
    {
        private readonly HttpStatusCode _deleteStatus;

        public FakeServer(HttpStatusCode deleteStatus)
        {
            _deleteStatus = deleteStatus;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/api/account/login"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new AccountDto { Email = "anna@test.example", UserName = "Anna" }) }
                : new HttpResponseMessage(_deleteStatus));
    }
}
