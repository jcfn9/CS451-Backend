
namespace Backend.DTOs;

public class ExpenseResponse
{
    public long ExpenseId { get; set; }

    public string Name { get; set; } = "";

    public long AmountMonthlyCents { get; set; }
}
