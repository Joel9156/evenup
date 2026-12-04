namespace EvenUp.Api.Dtos.Expenses;

// Single source of truth for the amount bounds, shared by the request DTOs and the AI chat
// resolver. The cap sits well below what the decimal(10,2) columns can hold (99,999,999.99),
// so a request that passes validation can never overflow the database.
public static class ExpenseLimits
{
    public const decimal MaxAmount = 1_000_000m;

    // Range(typeof(decimal), ...) takes its bounds as strings.
    public const string MinAmountText = "0.01";
    public const string MaxAmountText = "1000000";
    public const string AmountRangeMessage = "Amounts must be between 0.01 and 1,000,000.";
}
