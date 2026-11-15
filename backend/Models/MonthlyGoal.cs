namespace Backend.Models;

public class MonthlyGoal
{
    public long MonthlyGoalId { get; set; }
    public long UserId { get; set; }
    public long AmountCents { get; set; }
}