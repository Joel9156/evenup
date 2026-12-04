using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using EvenUp.Api.Data;
using EvenUp.Api.Dtos.Balances;
using EvenUp.Api.Models;
using Xunit;

namespace EvenUp.Api.Tests.Controllers;

// Regression tests for the bank-account exposure: POST /api/settlements/{id}/messages used to
// decrypt and return a creditor's saved account number to anyone who knew a settlement id.
public class SettlementsControllerTests : IClassFixture<ApiFactory>
{
    private const string AliceAccountNumber = "1234567890";

    private readonly ApiFactory _factory;

    public SettlementsControllerTests(ApiFactory factory) => _factory = factory;

    private record Seed(User Alice, Guid SettlementId);

    // Alice (signed-in, bank account on file) is owed $40 by Bob (guest).
    private async Task<Seed> SeedAsync()
    {
        var alice = await _factory.AddUserAsync("Alice", "Kiwibank", AliceAccountNumber);

        var settlementId = await _factory.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<EvenUpDbContext>();
            var group = new Group { Id = Guid.NewGuid(), Name = "Ski Trip", InviteCode = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), CreatedByUserId = alice.Id, CreatedAt = DateTime.UtcNow };
            var aliceMember = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = alice.Id, DisplayName = "Alice", IsGuest = false, JoinedAt = DateTime.UtcNow };
            var bob = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = null, DisplayName = "Bob", IsGuest = true, JoinedAt = DateTime.UtcNow };
            var snapshot = new List<SettlementTransactionResponse>
            {
                new() { FromMemberId = bob.Id, FromDisplayName = "Bob", ToMemberId = aliceMember.Id, ToDisplayName = "Alice", Amount = 40m },
            };
            var settlement = new Settlement { Id = Guid.NewGuid(), GroupId = group.Id, GeneratedAt = DateTime.UtcNow, SnapshotJson = JsonSerializer.Serialize(snapshot) };
            db.Groups.Add(group);
            db.Members.AddRange(aliceMember, bob);
            db.Settlements.Add(settlement);
            await db.SaveChangesAsync();
            return settlement.Id;
        });

        return new Seed(alice, settlementId);
    }

    private async Task<(HttpStatusCode Status, string Body)> PostMessagesAsync(Guid settlementId, User? caller)
    {
        var client = _factory.CreateClient();
        if (caller is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.CreateToken(caller));
        }

        var response = await client.PostAsJsonAsync($"/api/settlements/{settlementId}/messages", new { accountOverrides = Array.Empty<object>() });
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static bool AccountHidden(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement[0].GetProperty("accountHidden").GetBoolean();
    }

    [Fact]
    public async Task Messages_DuplicateAccountOverrides_Returns400()
    {
        var seed = await SeedAsync();
        var memberId = Guid.NewGuid();
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync($"/api/settlements/{seed.SettlementId}/messages", new
        {
            accountOverrides = new[]
            {
                new { memberId, bankName = "ANZ", accountNumber = "1" },
                new { memberId, bankName = "BNZ", accountNumber = "2" },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Messages_DistinctAccountOverrides_StillAccepted()
    {
        var seed = await SeedAsync();
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync($"/api/settlements/{seed.SettlementId}/messages", new
        {
            accountOverrides = new[]
            {
                new { memberId = Guid.NewGuid(), bankName = "ANZ", accountNumber = "1" },
                new { memberId = Guid.NewGuid(), bankName = "BNZ", accountNumber = "2" },
            },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Messages_WithoutToken_DoesNotLeakSavedAccountNumber()
    {
        var seed = await SeedAsync();

        var (status, body) = await PostMessagesAsync(seed.SettlementId, caller: null);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(AliceAccountNumber, body);
        Assert.True(AccountHidden(body));
    }

    [Fact]
    public async Task Messages_SignedInButNotAGroupMember_DoesNotLeakSavedAccountNumber()
    {
        var seed = await SeedAsync();
        var outsider = await _factory.AddUserAsync("Mallory");

        var (status, body) = await PostMessagesAsync(seed.SettlementId, outsider);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(AliceAccountNumber, body);
        Assert.True(AccountHidden(body));
    }

    [Fact]
    public async Task Messages_SignedInGroupMember_SeesSavedAccountNumber()
    {
        var seed = await SeedAsync();

        var (status, body) = await PostMessagesAsync(seed.SettlementId, seed.Alice);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(AliceAccountNumber, body);
        Assert.False(AccountHidden(body));
    }
}
