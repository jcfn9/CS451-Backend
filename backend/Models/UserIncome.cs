namespace Backend.Models;

public class UserIncome
{
    public long IncomeId { get; set; }
    public long UserId { get; set; }
    public long AmountMonthlyCents { get; set; }
    public string Name { get; set; } = "";
}