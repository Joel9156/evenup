namespace EvenUp.Api.Dtos.Settlements;

public class SettlementMessageResponse
{
    public Guid FromMemberId { get; set; }
    public string FromDisplayName { get; set; } = string.Empty;
    public Guid ToMemberId { get; set; }
    public string ToDisplayName { get; set; } = string.Empty;
    public decimal Amount { get; set; }

    // False when the recipient has no account on file and no override was supplied —
    // the message still generates, just without a "where to send it" line.
    public bool AccountInfoProvided { get; set; }

    // True when the recipient does have saved bank details but the caller isn't allowed to see
    // them (anonymous guest, or not a signed-in member of this group). Lets the UI say "sign in"
    // instead of the misleading "no account on file".
    public bool AccountHidden { get; set; }

    public string MessageText { get; set; } = string.Empty;
    public string MailtoLink { get; set; } = string.Empty;
    public string WhatsAppLink { get; set; } = string.Empty;
}
