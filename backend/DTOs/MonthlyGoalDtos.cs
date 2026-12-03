
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

// Used when creating or modifying a monthly goal.
public class MonthlyGoalRequest
{
    [Required]
    [Range(
        typeof(long),
        "1",
        "100000000000"
    )]
    public long? AmountCents { get; set; }
}

// Used when returning a monthly goal.
public class MonthlyGoalResponse
{
    public long MonthlyGoalId { get; set; }

    public long UserId { get; set; }

    public long AmountCents { get; set; }
}
