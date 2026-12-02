
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

public class BudgetItemRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = "";

    [Required]
    [Range(typeof(long), "0", "100000000000")]
    public long? AmountMonthlyCents { get; set; }
}
