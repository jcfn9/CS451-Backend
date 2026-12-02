
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

public class BudgetReportRequest
{
    [Required]
    [MaxLength(100)]
    public List<BudgetReportItemRequest> Income
    {
        get;
        set;
    } = null!;

    [Required]
    [MaxLength(100)]
    public List<BudgetReportItemRequest> Expenses
    {
        get;
        set;
    } = null!;
}
