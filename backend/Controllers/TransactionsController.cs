
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using Backend.Data;
using Backend.DTOs;
using Backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Backend.Controllers;

[ApiController]
[Authorize]
[Route("api/transactions")]
public class TransactionsController : ControllerBase
{
    private readonly AppDbContext _context;

    public TransactionsController(AppDbContext context)
    {
        _context = context;
    }

    // ==========================================
    // Authentication and ownership helpers
    // ==========================================

    private bool TryGetUserId(out long userId)
    {
        return long.TryParse(
            User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
            out userId
        ) && userId > 0;
    }

    private async Task<bool> UserExists(long userId)
    {
        return await _context.Users
            .AsNoTracking()
            .AnyAsync(u => u.UserId == userId);
    }

    private IQueryable<Transaction> OwnedTransactions(long userId)
    {
        return _context.Transactions
            .Where(t => t.UserId == userId);
    }

    private static TransactionResponse MapTransaction(
        Transaction transaction)
    {
        return new TransactionResponse
        {
            TransactionId = transaction.TransactionId,
            UserId = transaction.UserId,
            Date = transaction.Date,
            AmountCents = transaction.AmountCents
        };
    }

    private static bool IsValidMonth(string month)
    {
        if (month.Length != 7)
        {
            return false;
        }

        return DateOnly.TryParseExact(
            month + "-01",
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _
        );
    }

    // ==========================================
    // GET /api/transactions
    // GET /api/transactions?month=2026-10
    // ==========================================

    [HttpGet]
    public async Task<ActionResult<List<TransactionResponse>>>
        GetTransactions([FromQuery] string? month = null)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        if (Request.Query.ContainsKey("month") &&
            (month is null || !IsValidMonth(month)))
        {
            return BadRequest(new
            {
                message = "Month must use a valid YYYY-MM format."
            });
        }

        var query = OwnedTransactions(userId)
            .AsNoTracking();

        if (month is not null)
        {
            query = query.Where(
                t => t.Date.StartsWith(month + "-")
            );
        }

        var transactions = await query
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.TransactionId)
            .Select(t => new TransactionResponse
            {
                TransactionId = t.TransactionId,
                UserId = t.UserId,
                Date = t.Date,
                AmountCents = t.AmountCents
            })
            .ToListAsync();

        return Ok(transactions);
    }

    // ==========================================
    // GET /api/transactions/{transactionId}
    // ==========================================

    [HttpGet("{transactionId:long}")]
    public async Task<ActionResult<TransactionResponse>>
        GetTransaction(long transactionId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var transaction = await OwnedTransactions(userId)
            .AsNoTracking()
            .SingleOrDefaultAsync(
                t => t.TransactionId == transactionId
            );

        if (transaction is null)
        {
            return NotFound(new
            {
                message = "Transaction not found."
            });
        }

        return Ok(MapTransaction(transaction));
    }

    // ==========================================
    // GET /api/transactions/monthly-totals
    // ==========================================

    [HttpGet("monthly-totals")]
    public async Task<
        ActionResult<List<MonthlyTransactionTotalResponse>>>
        GetMonthlyTotals()
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var totals = await OwnedTransactions(userId)
            .AsNoTracking()
            .Where(t => t.Date.Length >= 10)
            .GroupBy(t => t.Date.Substring(0, 7))
            .Select(group => new MonthlyTransactionTotalResponse
            {
                Month = group.Key,
                TransactionCount = group.LongCount(),
                TotalAmountCents = group.Sum(
                    t => t.AmountCents
                )
            })
            .OrderBy(t => t.Month)
            .ToListAsync();

        return Ok(totals);
    }

    // ==========================================
    // POST /api/transactions
    // ==========================================

    [HttpPost]
    public async Task<ActionResult<TransactionResponse>>
        CreateTransaction(
            [FromBody] CreateTransactionRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var transaction = new Transaction
        {
            UserId = userId,

            Date = request.Date ??
                DateTime.UtcNow.ToString(
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture
                ),

            AmountCents = request.AmountCents!.Value
        };

        _context.Transactions.Add(transaction);

        await _context.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetTransaction),
            new
            {
                transactionId = transaction.TransactionId
            },
            MapTransaction(transaction)
        );
    }

    // ==========================================
    // PUT /api/transactions/{transactionId}
    // ==========================================

    [HttpPut("{transactionId:long}")]
    public async Task<ActionResult<TransactionResponse>>
        UpdateTransaction(
            long transactionId,
            [FromBody] UpdateTransactionRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        await using var dbTransaction =
            await _context.Database.BeginTransactionAsync();

        int updated = await OwnedTransactions(userId)
            .Where(t => t.TransactionId == transactionId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    t => t.Date,
                    request.Date
                )
                .SetProperty(
                    t => t.AmountCents,
                    request.AmountCents!.Value
                )
            );

        if (updated == 0)
        {
            return NotFound(new
            {
                message = "Transaction not found."
            });
        }

        var transaction = await OwnedTransactions(userId)
            .AsNoTracking()
            .SingleAsync(
                t => t.TransactionId == transactionId
            );

        await dbTransaction.CommitAsync();

        return Ok(MapTransaction(transaction));
    }

    // ==========================================
    // DELETE /api/transactions/{transactionId}
    // ==========================================

    [HttpDelete("{transactionId:long}")]
    public async Task<IActionResult>
        DeleteTransaction(long transactionId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        int deleted = await OwnedTransactions(userId)
            .Where(t => t.TransactionId == transactionId)
            .ExecuteDeleteAsync();

        if (deleted == 0)
        {
            return NotFound(new
            {
                message = "Transaction not found."
            });
        }

        return NoContent();
    }
}
