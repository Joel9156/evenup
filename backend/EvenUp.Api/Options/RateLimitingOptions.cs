namespace EvenUp.Api.Options;

public class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    // Per signed-in user, per minute. Each AI chat call is a paid OpenAI request.
    public int AiChatPermitsPerMinute { get; set; } = 10;
}
