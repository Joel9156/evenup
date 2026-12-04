using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using EvenUp.Api.Data;
using EvenUp.Api.Models;
using Xunit;

namespace EvenUp.Api.Tests.Controllers;

public class ExpensesControllerTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public ExpensesControllerTests(ApiFactory factory) => _factory = factory;

    private record Seed(Group Group, User AliceUser, Member Alice, Member Bob);

    // Alice is a signed-in member, Bob is a guest.
    private async Task<Seed> SeedGroupAsync()
    {
        var aliceUser = await _factory.AddUserAsync("Alice");

        return await _factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<EvenUpDbContext>();
            var group = new Group { Id = Guid.NewGuid(), Name = "Trip", InviteCode = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), CreatedByUserId = aliceUser.Id, CreatedAt = DateTime.UtcNow };
            var alice = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = aliceUser.Id, DisplayName = "Alice", IsGuest = false, JoinedAt = DateTime.UtcNow };
            var bob = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = null, DisplayName = "Bob", IsGuest = true, JoinedAt = DateTime.UtcNow };
            db.Groups.Add(group);
            db.Members.AddRange(alice, bob);
            await db.SaveChangesAsync();
            return new Seed(group, aliceUser, alice, bob);
        });
    }

    private static object CreateBody(Guid paidBy, Guid createdBy, decimal total, params (Guid MemberId, decimal Amount)[] shares) => new
    {
        description = "Dinner",
        totalAmount = total,
        paidByMemberId = paidBy,
        createdByMemberId = createdBy,
        shares = shares.Select(s => new { memberId = s.MemberId, amount = s.Amount }).ToArray(),
    };

    [Fact]
    public async Task Create_TotalAboveLimit_Returns400()
    {
        var seed = await SeedGroupAsync();
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Bob.Id, seed.Bob.Id, 1_000_000.01m, (seed.Bob.Id, 1_000_000.01m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_TotalExactlyAtLimit_Succeeds()
    {
        var seed = await SeedGroupAsync();
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Bob.Id, seed.Bob.Id, 1_000_000m, (seed.Bob.Id, 1_000_000m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Create_ZeroTotal_Returns400()
    {
        var seed = await SeedGroupAsync();
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Bob.Id, seed.Bob.Id, 0m, (seed.Bob.Id, 0.01m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_TotalAboveLimit_Returns400()
    {
        var seed = await SeedGroupAsync();
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.CreateToken(seed.AliceUser));

        var created = await client.PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Alice.Id, seed.Alice.Id, 40m, (seed.Alice.Id, 40m)));
        created.EnsureSuccessStatusCode();
        var expenseId = (await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();

        var response = await client.PutAsJsonAsync($"/api/expenses/{expenseId}", new
        {
            description = "Dinner",
            totalAmount = 1_000_000.01m,
            paidByMemberId = seed.Alice.Id,
            shares = new[] { new { memberId = seed.Alice.Id, amount = 1_000_000.01m } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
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

    // Identity binding: CreatedByMemberId is client-supplied, so the server must check it
    // against who is actually calling.

    [Fact]
    public async Task Create_AsSignedInMemberWithoutToken_Returns401()
    {
        var seed = await SeedGroupAsync();

        var response = await ClientFor(null).PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Alice.Id, seed.Alice.Id, 40m, (seed.Alice.Id, 40m)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_AsAnotherUsersMember_Returns403()
    {
        var seed = await SeedGroupAsync();
        var mallory = await _factory.AddUserAsync("Mallory");

        var response = await ClientFor(mallory).PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Alice.Id, seed.Alice.Id, 40m, (seed.Alice.Id, 40m)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_AsOwnMemberWithToken_Succeeds()
    {
        var seed = await SeedGroupAsync();

        var response = await ClientFor(seed.AliceUser).PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Alice.Id, seed.Alice.Id, 40m, (seed.Alice.Id, 40m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Create_AsGuestMemberWithoutToken_StillSucceeds()
    {
        var seed = await SeedGroupAsync();

        var response = await ClientFor(null).PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Bob.Id, seed.Bob.Id, 40m, (seed.Alice.Id, 20m), (seed.Bob.Id, 20m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Create_SignedInUserActingAsAGuestMember_Returns403()
    {
        var seed = await SeedGroupAsync();

        var response = await ClientFor(seed.AliceUser).PostAsJsonAsync($"/api/groups/{seed.Group.Id}/expenses",
            CreateBody(seed.Bob.Id, seed.Bob.Id, 40m, (seed.Bob.Id, 40m)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
