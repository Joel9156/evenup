using EvenUp.Api.Dtos.Settlements;

namespace EvenUp.Api.Services;

public interface ISettlementMessageService
{
    // requestingUserId is the signed-in caller, or null for an anonymous guest. Saved bank
    // details are only decrypted for a caller who is a signed-in member of the settlement's group.
    Task<List<SettlementMessageResponse>?> GenerateMessagesAsync(Guid settlementId, Guid? requestingUserId, GenerateSettlementMessagesRequest request, CancellationToken ct = default);
}
