
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

public class EmergencyFundAmountRequest
{
    [Required]
    [Range(
        typeof(long),
        "1",
        "100000000000"
    )]
    public long? AmountCents { get; set; }
}
