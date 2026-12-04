using System.ComponentModel.DataAnnotations;

namespace EvenUp.Api.Dtos.Expenses;

public class ExpenseShareRequest
{
    [Required]
    public Guid MemberId { get; set; }

    [Range(typeof(decimal), ExpenseLimits.MinAmountText, ExpenseLimits.MaxAmountText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = ExpenseLimits.AmountRangeMessage)]
    public decimal Amount { get; set; }
}
