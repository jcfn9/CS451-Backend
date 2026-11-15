namespace Backend.Models;

public class EmergencyFund
{
    public long EmergencyFundId { get; set; }
    public long UserId { get; set; }
    public long AmountCents { get; set; }
    public long GoalNumberCents { get; set; }
}