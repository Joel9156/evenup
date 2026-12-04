using Microsoft.AspNetCore.Mvc;
using EvenUp.Api.Dtos.Settlements;
using EvenUp.Api.Extensions;
using EvenUp.Api.Services;

namespace EvenUp.Api.Controllers;

[ApiController]
[Route("api/settlements/{settlementId:guid}")]
public class SettlementsController(ISettlementMessageService settlementMessageService) : ControllerBase
{
    [HttpPost("messages")]
    public async Task<ActionResult<List<SettlementMessageResponse>>> GenerateMessages(
        Guid settlementId, GenerateSettlementMessagesRequest request, CancellationToken ct)
    {
        // Left public so guests can still generate messages, but saved bank details are only
        // decrypted for a signed-in group member — see SettlementMessageService.
        Guid? signedInUserId = User.Identity?.IsAuthenticated == true ? User.GetUserId() : null;

        var messages = await settlementMessageService.GenerateMessagesAsync(settlementId, signedInUserId, request, ct);
        return messages is null ? NotFound() : Ok(messages);
    }
}
