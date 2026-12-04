using System.ComponentModel.DataAnnotations;

namespace EvenUp.Api.Dtos.Expenses;

public class UpdateExpenseRequest
{
    [Required, MinLength(1), MaxLength(200)]
    public string Description { get; set; } = string.Empty;

    [Range(typeof(decimal), ExpenseLimits.MinAmountText, ExpenseLimits.MaxAmountText, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = ExpenseLimits.AmountRangeMessage)]
    public decimal TotalAmount { get; set; }

    [Required]
    public Guid PaidByMemberId { get; set; }

    [Required, MinLength(1)]
    public List<ExpenseShareRequest> Shares { get; set; } = [];
}
