namespace Backend.Models;

public class Password
{
    public long UserId { get; set; }
    public string PasswordHash { get; set; } = "";
    public string DateCreated { get; set; } = "";
}