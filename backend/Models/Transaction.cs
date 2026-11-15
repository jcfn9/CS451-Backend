namespace Backend.Models;

public class Transaction
{
    public long TransactionId { get; set; }
    public long UserId { get; set; }
    public string Date { get; set; } = "";
    public long AmountCents { get; set; }
}