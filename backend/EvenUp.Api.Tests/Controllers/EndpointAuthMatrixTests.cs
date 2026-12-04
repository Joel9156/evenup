using System.Net;
using System.Text;
using Xunit;

namespace EvenUp.Api.Tests.Controllers;

// Pins down which routes require a sign-in and which are deliberately public, so adding or
// removing an [Authorize] by accident fails a test. The public list is the known, accepted
// surface documented in the README ("Known limitations") — shrinking it is welcome, growing
// it should be a conscious decision that updates this list.
public class EndpointAuthMatrixTests : IClassFixture<ApiFactory>
{
    private static readonly string G = Guid.NewGuid().ToString();
    private static readonly string M = Guid.NewGuid().ToString();

    private readonly HttpClient _client;

    public EndpointAuthMatrixTests(ApiFactory factory) => _client = factory.CreateClient();

    public static TheoryData<string, string> ProtectedEndpoints => new()
    {
        { "GET", "/api/groups" },
        { "POST", "/api/groups" },
        { "GET", "/api/auth/me" },
        { "PUT", "/api/auth/me/account" },
        { "POST", $"/api/groups/{G}/members" },
        { "PUT", $"/api/groups/{G}/members/{M}" },
        { "DELETE", $"/api/groups/{G}/members/{M}" },
        { "PUT", $"/api/expenses/{M}" },
        { "DELETE", $"/api/expenses/{M}" },
        { "POST", $"/api/groups/{G}/ai-chat" },
    };

    public static TheoryData<string, string> PublicEndpoints => new()
    {
        { "POST", "/api/auth/register" },
        { "POST", "/api/auth/login" },
        { "GET", $"/api/groups/{G}" },
        { "GET", "/api/groups/join/NOSUCHCODE" },
        { "POST", $"/api/groups/{G}/join" },
        { "GET", $"/api/groups/{G}/expenses" },
        { "POST", $"/api/groups/{G}/expenses" },
        { "GET", $"/api/groups/{G}/balances" },
        { "POST", $"/api/groups/{G}/settle" },
        { "POST", $"/api/settlements/{M}/messages" },
    };

    private Task<HttpResponseMessage> SendAnonymousAsync(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PUT")
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }
        return _client.SendAsync(request);
    }

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public async Task ProtectedEndpoint_WithoutToken_Returns401(string method, string path)
    {
        var response = await SendAnonymousAsync(method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(PublicEndpoints))]
    public async Task PublicEndpoint_WithoutToken_IsNotRejectedAsUnauthenticated(string method, string path)
    {
        var response = await SendAnonymousAsync(method, path);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
