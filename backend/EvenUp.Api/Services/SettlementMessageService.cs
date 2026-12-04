using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using EvenUp.Api.Data;
using EvenUp.Api.Dtos.Balances;
using EvenUp.Api.Dtos.Settlements;
using EvenUp.Api.Options;

namespace EvenUp.Api.Services;

public class SettlementMessageService(
    EvenUpDbContext db,
    IAccountEncryptionService accountEncryption,
    IOptions<FrontendOptions> frontendOptions) : ISettlementMessageService
{
    private record AccountInfo(string BankName, string AccountNumber);

    public async Task<List<SettlementMessageResponse>?> GenerateMessagesAsync(Guid settlementId, Guid? requestingUserId, GenerateSettlementMessagesRequest request, CancellationToken ct = default)
    {
        var settlement = await db.Settlements
            .Include(s => s.Group)
            .FirstOrDefaultAsync(s => s.Id == settlementId, ct);

        if (settlement is null)
        {
            return null;
        }

        var transactions = JsonSerializer.Deserialize<List<SettlementTransactionResponse>>(settlement.SnapshotJson) ?? [];

        var members = await db.Members
            .Include(m => m.User)
            .Where(m => m.GroupId == settlement.GroupId)
            .ToListAsync(ct);
        var membersById = members.ToDictionary(m => m.Id);

        // Saved (server-side) bank details are only revealed to a signed-in member of this group.
        // Guests have no way to prove who they are, so they never get them.
        var canSeeSavedAccounts = requestingUserId is Guid callerId && members.Any(m => m.UserId == callerId);

        var overridesByMember = request.AccountOverrides.ToDictionary(o => o.MemberId, o => new AccountInfo(o.BankName, o.AccountNumber));

        var shareLink = $"{frontendOptions.Value.BaseUrl.TrimEnd('/')}/groups/{settlement.GroupId}";

        return transactions.Select(t => BuildMessage(t, settlement.Group.Name, membersById, overridesByMember, shareLink, canSeeSavedAccounts)).ToList();
    }

    private SettlementMessageResponse BuildMessage(
        SettlementTransactionResponse transaction,
        string groupName,
        Dictionary<Guid, Models.Member> membersById,
        Dictionary<Guid, AccountInfo> overrides,
        string shareLink,
        bool canSeeSavedAccounts)
    {
        var (accountInfo, accountHidden) = ResolveAccountInfo(transaction.ToMemberId, membersById, overrides, canSeeSavedAccounts);

        // TODO: currency is hardcoded to USD for now — plan is to make it a per-group setting later.
        var accountLine = accountInfo is not null
            ? $"Account: {accountInfo.BankName} {accountInfo.AccountNumber} ({transaction.ToDisplayName})"
            : accountHidden
                ? "Account: hidden - sign in as a member of this group to see it"
                : "Account: no account on file - please check with the recipient directly";

        var messageText = $"""
            [{groupName}] Settlement summary

            {transaction.ToDisplayName}, you're owed ${transaction.Amount:N2} from {transaction.FromDisplayName}.
            ({transaction.FromDisplayName}, please send ${transaction.Amount:N2} to {transaction.ToDisplayName})

            {accountLine}

            View the full settlement: {shareLink}
            """;

        return new SettlementMessageResponse
        {
            FromMemberId = transaction.FromMemberId,
            FromDisplayName = transaction.FromDisplayName,
            ToMemberId = transaction.ToMemberId,
            ToDisplayName = transaction.ToDisplayName,
            Amount = transaction.Amount,
            AccountInfoProvided = accountInfo is not null,
            AccountHidden = accountHidden,
            MessageText = messageText,
            MailtoLink = $"mailto:?subject={Uri.EscapeDataString($"[{groupName}] Settlement summary")}&body={Uri.EscapeDataString(messageText)}",
            WhatsAppLink = $"https://wa.me/?text={Uri.EscapeDataString(messageText)}",
        };
    }

    // accountHidden is true only when the recipient has saved details that this caller may not
    // see and no caller-supplied override stands in for them.
    private (AccountInfo? Info, bool Hidden) ResolveAccountInfo(Guid creditorMemberId, Dictionary<Guid, Models.Member> membersById, Dictionary<Guid, AccountInfo> overrides, bool canSeeSavedAccounts)
    {
        var hasSavedAccount = false;

        if (membersById.TryGetValue(creditorMemberId, out var member) &&
            member.User is { AccountNumberEncrypted: not null, BankName: not null } user)
        {
            if (canSeeSavedAccounts)
            {
                return (new AccountInfo(user.BankName, accountEncryption.Decrypt(user.AccountNumberEncrypted)), false);
            }

            hasSavedAccount = true;
        }

        var overrideInfo = overrides.GetValueOrDefault(creditorMemberId);
        return (overrideInfo, hasSavedAccount && overrideInfo is null);
    }
}
