
namespace Backend.DTOs;

public class AccountResponse
{
    public string AccountId { get; set; } = "";

    public long ResourceId { get; set; }

    public string AccountType { get; set; } = "";

    public string Name { get; set; } = "";

    public long? AmountCents { get; set; }

    public long? GoalNumberCents { get; set; }

    public long? RemainingCents { get; set; }

    public decimal? ProgressPercentage { get; set; }

    public bool? GoalReached { get; set; }

    public int? ItemCount { get; set; }
}
