using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using EvenUp.Api.Data;
using EvenUp.Api.Dtos.Balances;
using EvenUp.Api.Dtos.Settlements;
using EvenUp.Api.Models;
using EvenUp.Api.Options;
using EvenUp.Api.Services;
using Xunit;

namespace EvenUp.Api.Tests.Services;

public class SettlementMessageServiceTests
{
    private static EvenUpDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<EvenUpDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new EvenUpDbContext(options);
    }

    private static AesAccountEncryptionService CreateEncryption()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new EncryptionOptions
        {
            AesKeyBase64 = Convert.ToBase64String(new byte[32]),
        });
        return new AesAccountEncryptionService(options);
    }

    private static SettlementMessageService CreateService(EvenUpDbContext db, AesAccountEncryptionService encryption)
    {
        var frontendOptions = Microsoft.Extensions.Options.Options.Create(new FrontendOptions { BaseUrl = "http://localhost:5173" });
        return new SettlementMessageService(db, encryption, frontendOptions);
    }

    private record SeededScenario(Group Group, Member Alice, Member Bob, Settlement Settlement);

    // Alice (sign-in, has a bank account on file) is owed $40 by Bob (guest, no account on file).
    private static async Task<SeededScenario> SeedScenarioAsync(EvenUpDbContext db, AesAccountEncryptionService encryption)
    {
        var aliceUser = new User
        {
            Id = Guid.NewGuid(),
            Email = $"{Guid.NewGuid()}@example.com",
            PasswordHash = "x",
            DisplayName = "Alice",
            BankName = "Kiwibank",
            AccountNumberEncrypted = encryption.Encrypt("1234567890"),
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(aliceUser);

        var group = new Group { Id = Guid.NewGuid(), Name = "Ski Trip", InviteCode = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), CreatedByUserId = aliceUser.Id, CreatedAt = DateTime.UtcNow };
        db.Groups.Add(group);

        var alice = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = aliceUser.Id, DisplayName = "Alice", IsGuest = false, JoinedAt = DateTime.UtcNow };
        var bob = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = null, DisplayName = "Bob", IsGuest = true, JoinedAt = DateTime.UtcNow };
        db.Members.AddRange(alice, bob);

        var snapshot = new List<SettlementTransactionResponse>
        {
            new() { FromMemberId = bob.Id, FromDisplayName = "Bob", ToMemberId = alice.Id, ToDisplayName = "Alice", Amount = 40m },
        };

        var settlement = new Settlement
        {
            Id = Guid.NewGuid(),
            GroupId = group.Id,
            GeneratedAt = DateTime.UtcNow,
            SnapshotJson = JsonSerializer.Serialize(snapshot),
        };
        db.Settlements.Add(settlement);

        await db.SaveChangesAsync();

        return new SeededScenario(group, alice, bob, settlement);
    }

    [Fact]
    public async Task GenerateMessagesAsync_UnknownSettlement_ReturnsNull()
    {
        using var db = CreateDb();
        var sut = CreateService(db, CreateEncryption());

        var result = await sut.GenerateMessagesAsync(Guid.NewGuid(), null, new GenerateSettlementMessagesRequest());

        Assert.Null(result);
    }

    [Fact]
    public async Task GenerateMessagesAsync_CreditorWithAccountOnFile_DecryptsAndIncludesAccountLine()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();
        var seed = await SeedScenarioAsync(db, encryption);
        var sut = CreateService(db, encryption);

        var result = await sut.GenerateMessagesAsync(seed.Settlement.Id, seed.Alice.UserId, new GenerateSettlementMessagesRequest());

        var message = Assert.Single(result!);
        Assert.True(message.AccountInfoProvided);
        Assert.False(message.AccountHidden);
        Assert.Contains("Kiwibank", message.MessageText);
        Assert.Contains("1234567890", message.MessageText); // decrypted, not the ciphertext
    }

    [Fact]
    public async Task GenerateMessagesAsync_AnonymousCaller_SavedAccountIsHiddenNotDecrypted()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();
        var seed = await SeedScenarioAsync(db, encryption);
        var sut = CreateService(db, encryption);

        var result = await sut.GenerateMessagesAsync(seed.Settlement.Id, null, new GenerateSettlementMessagesRequest());

        var message = Assert.Single(result!);
        Assert.False(message.AccountInfoProvided);
        Assert.True(message.AccountHidden);
        Assert.DoesNotContain("1234567890", message.MessageText);
        Assert.DoesNotContain("1234567890", message.MailtoLink);
        Assert.DoesNotContain("1234567890", message.WhatsAppLink);
        Assert.DoesNotContain("Kiwibank", message.MessageText);
    }

    [Fact]
    public async Task GenerateMessagesAsync_SignedInUserOutsideTheGroup_SavedAccountIsHidden()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();
        var seed = await SeedScenarioAsync(db, encryption);
        var sut = CreateService(db, encryption);

        var result = await sut.GenerateMessagesAsync(seed.Settlement.Id, Guid.NewGuid(), new GenerateSettlementMessagesRequest());

        var message = Assert.Single(result!);
        Assert.True(message.AccountHidden);
        Assert.DoesNotContain("1234567890", message.MessageText);
    }

    [Fact]
    public async Task GenerateMessagesAsync_AnonymousCallerSuppliesOverrideForHiddenAccount_OverrideIsUsed()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();
        var seed = await SeedScenarioAsync(db, encryption);
        var sut = CreateService(db, encryption);

        var request = new GenerateSettlementMessagesRequest
        {
            AccountOverrides = [new AccountOverride { MemberId = seed.Alice.Id, BankName = "ANZ", AccountNumber = "99998888" }],
        };
        var result = await sut.GenerateMessagesAsync(seed.Settlement.Id, null, request);

        var message = Assert.Single(result!);
        Assert.True(message.AccountInfoProvided);
        Assert.False(message.AccountHidden);
        Assert.Contains("99998888", message.MessageText);
        Assert.DoesNotContain("1234567890", message.MessageText);
    }

    [Fact]
    public async Task GenerateMessagesAsync_CreditorIsGuestWithoutOverride_AccountInfoNotProvided()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();

        // Flip the scenario: make Bob (guest) the one who is owed money, so there's no
        // on-file account and no override supplied.
        var aliceUser = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid()}@example.com", PasswordHash = "x", DisplayName = "Alice", CreatedAt = DateTime.UtcNow };
        db.Users.Add(aliceUser);
        var group = new Group { Id = Guid.NewGuid(), Name = "Trip", InviteCode = "ABCDEFGH", CreatedByUserId = aliceUser.Id, CreatedAt = DateTime.UtcNow };
        db.Groups.Add(group);
        var alice = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = aliceUser.Id, DisplayName = "Alice", IsGuest = false, JoinedAt = DateTime.UtcNow };
        var bob = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = null, DisplayName = "Bob", IsGuest = true, JoinedAt = DateTime.UtcNow };
        db.Members.AddRange(alice, bob);

        var snapshot = new List<SettlementTransactionResponse>
        {
            new() { FromMemberId = alice.Id, FromDisplayName = "Alice", ToMemberId = bob.Id, ToDisplayName = "Bob", Amount = 15m },
        };
        var settlement = new Settlement { Id = Guid.NewGuid(), GroupId = group.Id, GeneratedAt = DateTime.UtcNow, SnapshotJson = JsonSerializer.Serialize(snapshot) };
        db.Settlements.Add(settlement);
        await db.SaveChangesAsync();

        var sut = CreateService(db, encryption);

        var result = await sut.GenerateMessagesAsync(settlement.Id, null, new GenerateSettlementMessagesRequest());

        var message = Assert.Single(result!);
        Assert.False(message.AccountInfoProvided);
        Assert.False(message.AccountHidden); // genuinely no account — not the same as "hidden from you"
        Assert.Contains("no account on file", message.MessageText);
    }

    [Fact]
    public async Task GenerateMessagesAsync_OverrideSuppliedForGuestCreditor_IsUsed()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();

        var aliceUser = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid()}@example.com", PasswordHash = "x", DisplayName = "Alice", CreatedAt = DateTime.UtcNow };
        db.Users.Add(aliceUser);
        var group = new Group { Id = Guid.NewGuid(), Name = "Trip", InviteCode = "ZYXWVUTS", CreatedByUserId = aliceUser.Id, CreatedAt = DateTime.UtcNow };
        db.Groups.Add(group);
        var alice = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = aliceUser.Id, DisplayName = "Alice", IsGuest = false, JoinedAt = DateTime.UtcNow };
        var bob = new Member { Id = Guid.NewGuid(), GroupId = group.Id, UserId = null, DisplayName = "Bob", IsGuest = true, JoinedAt = DateTime.UtcNow };
        db.Members.AddRange(alice, bob);

        var snapshot = new List<SettlementTransactionResponse>
        {
            new() { FromMemberId = alice.Id, FromDisplayName = "Alice", ToMemberId = bob.Id, ToDisplayName = "Bob", Amount = 15m },
        };
        var settlement = new Settlement { Id = Guid.NewGuid(), GroupId = group.Id, GeneratedAt = DateTime.UtcNow, SnapshotJson = JsonSerializer.Serialize(snapshot) };
        db.Settlements.Add(settlement);
        await db.SaveChangesAsync();

        var sut = CreateService(db, encryption);

        var request = new GenerateSettlementMessagesRequest
        {
            AccountOverrides = [new AccountOverride { MemberId = bob.Id, BankName = "ANZ", AccountNumber = "99998888" }],
        };
        var result = await sut.GenerateMessagesAsync(settlement.Id, null, request);

        var message = Assert.Single(result!);
        Assert.True(message.AccountInfoProvided);
        Assert.Contains("ANZ", message.MessageText);
        Assert.Contains("99998888", message.MessageText);
    }

    [Fact]
    public async Task GenerateMessagesAsync_ShareLinks_AreUrlEncodedAndPointToCorrectHosts()
    {
        using var db = CreateDb();
        var encryption = CreateEncryption();
        var seed = await SeedScenarioAsync(db, encryption);
        var sut = CreateService(db, encryption);

        var result = await sut.GenerateMessagesAsync(seed.Settlement.Id, seed.Alice.UserId, new GenerateSettlementMessagesRequest());

        var message = Assert.Single(result!);
        Assert.StartsWith("mailto:?subject=", message.MailtoLink);
        Assert.StartsWith("https://wa.me/?text=", message.WhatsAppLink);
        Assert.DoesNotContain(" ", message.WhatsAppLink); // spaces must be percent-encoded, not literal
    }
}
