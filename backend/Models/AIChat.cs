namespace Backend.Models;

public class AIChat
{
    public long MessageId { get; set; }
    public long UserId { get; set; }
    public string Message { get; set; } = "";
    public string DateCreated { get; set; } = "";
}