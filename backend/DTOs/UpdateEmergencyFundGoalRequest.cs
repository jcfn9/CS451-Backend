
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

public class UpdateEmergencyFundGoalRequest
{
    [Required]
    [Range(
        typeof(long),
        "1",
        "100000000000"
    )]
    public long? GoalNumberCents { get; set; }
}
