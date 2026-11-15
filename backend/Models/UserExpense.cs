namespace Backend.Models;

public class UserExpense
{
    public long ExpenseId { get; set; }
    public long UserId { get; set; }
    public long AmountMonthlyCents { get; set; }
    public string Name { get; set; } = "";
}