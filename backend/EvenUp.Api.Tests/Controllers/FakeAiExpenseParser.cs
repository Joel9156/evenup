using EvenUp.Api.Dtos.AiChat;
using EvenUp.Api.Services;

namespace EvenUp.Api.Tests.Controllers;

// Replaces the real OpenAI-backed parser in the test host: always answers with a clarification
// question, so controller tests exercise routing, auth, validation and rate limiting without
// network access or an API key.
public class FakeAiExpenseParser : IAiExpenseParser
{
    public Task<AiChatParseResult> ParseAsync(
        IReadOnlyList<string> memberNames,
        IReadOnlyList<EditableExpenseContext> editableExpenses,
        IReadOnlyList<AiChatMessageDto> conversation,
        CancellationToken ct = default)
        => Task.FromResult(new AiChatParseResult([], new LogExpenseToolResult("", 0, "", [], [], true, "Could you tell me more?")));
}
