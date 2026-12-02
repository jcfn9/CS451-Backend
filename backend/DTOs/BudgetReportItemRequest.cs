
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

public class BudgetReportItemRequest : BudgetItemRequest
{
    [Range(typeof(long), "1", "9223372036854775807")]
    public long? Id { get; set; }
}
