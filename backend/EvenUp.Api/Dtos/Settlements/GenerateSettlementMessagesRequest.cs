using System.ComponentModel.DataAnnotations;

namespace EvenUp.Api.Dtos.Settlements;

public class GenerateSettlementMessagesRequest : IValidatableObject
{
    public List<AccountOverride> AccountOverrides { get; set; } = [];

    // Two overrides for the same member are ambiguous (which one wins?), and the service keys
    // them by member id — so reject the request as a 400 here instead of letting the
    // duplicate-key exception surface as a 500.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AccountOverrides.Select(o => o.MemberId).Distinct().Count() != AccountOverrides.Count)
        {
            yield return new ValidationResult(
                "Only one account override can be supplied per member.",
                [nameof(AccountOverrides)]);
        }
    }
}
