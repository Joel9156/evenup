namespace EvenUp.Api.Dtos.AiChat;

// Bounds on what one AI chat request may carry. The frontend resends the whole conversation
// every turn, so without a cap a long chat (or a hostile client) grows the prompt — and the
// per-call token cost — without limit.
public static class AiChatLimits
{
    public const int MaxMessages = 20;
    public const int MaxMessageLength = 2000;
}
