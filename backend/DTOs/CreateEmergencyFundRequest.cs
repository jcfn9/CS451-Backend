
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

public class CreateEmergencyFundRequest
{
    [Required]
    [Range(
        typeof(long),
        "1",
        "100000000000"
    )]
    public long? GoalNumberCents { get; set; }

    [Range(
        typeof(long),
        "0",
        "100000000000"
    )]
    public long AmountCents { get; set; } = 0;
}
