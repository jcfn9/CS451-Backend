
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Backend.DTOs;

// Request used when creating a transaction.
public class CreateTransactionRequest : IValidatableObject
{
    [Required]
    [Range(typeof(long), "1", "100000000000")]
    public long? AmountCents { get; set; }

    [StringLength(10)]
    public string? Date { get; set; }

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        // An omitted date is permitted.
        // The controller will use the current UTC date.
        if (Date is null)
        {
            yield break;
        }

        if (!DateOnly.TryParseExact(
                Date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
        {
            yield return new ValidationResult(
                "Date must be a valid calendar date in YYYY-MM-DD format.",
                new[] { nameof(Date) }
            );
        }
    }
}

// Request used when updating an existing transaction.
public class UpdateTransactionRequest : IValidatableObject
{
    [Required]
    [Range(typeof(long), "1", "100000000000")]
    public long? AmountCents { get; set; }

    [Required]
    [StringLength(10, MinimumLength = 10)]
    public string Date { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (!DateOnly.TryParseExact(
                Date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
        {
            yield return new ValidationResult(
                "Date must be a valid calendar date in YYYY-MM-DD format.",
                new[] { nameof(Date) }
            );
        }
    }
}

// Response representing an individual transaction.
public class TransactionResponse
{
    public long TransactionId { get; set; }

    public long UserId { get; set; }

    public string Date { get; set; } = "";

    public long AmountCents { get; set; }
}

// Response representing aggregated transactions
// for a specific calendar month.
public class MonthlyTransactionTotalResponse
{
    public string Month { get; set; } = "";

    public long TransactionCount { get; set; }

    public long TotalAmountCents { get; set; }
}
