
namespace Backend.DTOs;

public class AccountsOverviewResponse
{
    public int AccountProgress { get; set; }

    public bool HasEmergencyFund { get; set; }

    public bool AdditionalAccountsUnlocked { get; set; }

    public long TotalSavingsCents { get; set; }

    public int AccountCount { get; set; }

    public int WishlistCount { get; set; }

    public EmergencyFundResponse? EmergencyFund
    {
        get;
        set;
    }

    public List<AccountResponse> Accounts
    {
        get;
        set;
    } = new();
}
