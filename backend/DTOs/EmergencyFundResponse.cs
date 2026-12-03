
namespace Backend.DTOs;

public class EmergencyFundResponse
{
    public long EmergencyFundId { get; set; }

    public long UserId { get; set; }

    public string Name { get; set; } =
        "Emergency Savings";

    public long AmountCents { get; set; }

    public long GoalNumberCents { get; set; }

    public long RemainingCents { get; set; }

    public decimal ProgressPercentage { get; set; }

    public bool GoalReached { get; set; }
}
