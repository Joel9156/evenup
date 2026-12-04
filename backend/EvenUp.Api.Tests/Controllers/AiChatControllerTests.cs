using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using EvenUp.Api.Data;
using EvenUp.Api.Models;
using Xunit;

namespace EvenUp.Api.Tests.Controllers;

public class AiChatControllerTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public AiChatControllerTests(ApiFactory factory) => _factory = factory;

    private record Seed(User User, Guid GroupId);

    // A signed-in user who is the only member of their own group.
    private async Task<Seed> SeedMemberAsync()
    {
        var user = await _factory.AddUserAsync("Alice");
        var groupId = await _factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<EvenUpDbContext>();
            var group = new Group { Id = Guid.NewGuid(), Name = "Trip", InviteCode = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), CreatedByUserId = user.Id, CreatedAt = DateTime.UtcNow };
            db.Groups.Add(group);
            db.Members.Add(new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = user.Id, DisplayName = "Alice", IsGuest = false, JoinedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return group.Id;
        });
        return new Seed(user, groupId);
    }

    private HttpClient ClientFor(User? user)
    {
        var client = _factory.CreateClient();
        if (user is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.CreateToken(user));
        }
        return client;
    }

    private static object Request(int messageCount = 1, int contentLength = 10) => new
    {
        messages = Enumerable.Range(0, messageCount)
            .Select(i => new { role = i % 2 == 0 ? "user" : "assistant", content = new string('x', contentLength) })
            .ToArray(),
    };

    [Fact]
    public async Task Chat_WithoutToken_Returns401()
    {
        var seed = await SeedMemberAsync();

        var response = await ClientFor(null).PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Chat_MemberWithinLimit_Succeeds()
    {
        var seed = await SeedMemberAsync();

        var response = await ClientFor(seed.User).PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Chat_MoreThanTenRequestsPerMinute_Returns429WithReadableMessage()
    {
        var seed = await SeedMemberAsync();
        var client = ClientFor(seed.User);

        for (var i = 0; i < 10; i++)
        {
            var ok = await client.PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request());
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        var limited = await client.PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request());

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var body = await limited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Chat_OneUsersLimit_DoesNotAffectAnotherUser()
    {
        var heavy = await SeedMemberAsync();
        var other = await SeedMemberAsync();
        var heavyClient = ClientFor(heavy.User);

        for (var i = 0; i < 11; i++)
        {
            await heavyClient.PostAsJsonAsync($"/api/groups/{heavy.GroupId}/ai-chat", Request());
        }

        var response = await ClientFor(other.User).PostAsJsonAsync($"/api/groups/{other.GroupId}/ai-chat", Request());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Chat_MoreThanTwentyMessages_Returns400()
    {
        var seed = await SeedMemberAsync();

        var response = await ClientFor(seed.User).PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request(messageCount: 21));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_MessageLongerThan2000Chars_Returns400()
    {
        var seed = await SeedMemberAsync();

        var response = await ClientFor(seed.User).PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request(contentLength: 2001));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_ExactlyAtMessageAndLengthLimits_Succeeds()
    {
        var seed = await SeedMemberAsync();

        var response = await ClientFor(seed.User).PostAsJsonAsync($"/api/groups/{seed.GroupId}/ai-chat", Request(messageCount: 20, contentLength: 2000));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
