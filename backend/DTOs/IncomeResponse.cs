
namespace Backend.DTOs;

public class IncomeResponse
{
    public long IncomeId { get; set; }

    public string Name { get; set; } = "";

    public long AmountMonthlyCents { get; set; }
}
