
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
[Route("api/budget")]
public class BudgetController : ControllerBase
{
    private readonly AppDbContext _context;

    public BudgetController(AppDbContext context)
    {
        _context = context;
    }

    // ==========================================
    // AUTHENTICATED USER
    // ==========================================

    private bool TryGetUserId(out long userId)
    {
        string? claim = User.FindFirst(
            JwtRegisteredClaimNames.Sub
        )?.Value;

        return long.TryParse(claim, out userId)
            && userId > 0;
    }

    // ==========================================
    // RESPONSE MAPPING
    // ==========================================

    private static IncomeResponse MapIncome(UserIncome income)
    {
        return new IncomeResponse
        {
            IncomeId = income.IncomeId,
            Name = income.Name,
            AmountMonthlyCents = income.AmountMonthlyCents
        };
    }

    private static ExpenseResponse MapExpense(UserExpense expense)
    {
        return new ExpenseResponse
        {
            ExpenseId = expense.ExpenseId,
            Name = expense.Name,
            AmountMonthlyCents = expense.AmountMonthlyCents
        };
    }

    // ==========================================
    // BUDGET SUMMARY
    // ==========================================

    private async Task<BudgetSummaryResponse> BuildSummary(
        long userId
    )
    {
        var income = await _context.UserIncome
            .AsNoTracking()
            .Where(i => i.UserId == userId)
            .OrderBy(i => i.IncomeId)
            .ToListAsync();

        var expenses = await _context.UserExpenses
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.ExpenseId)
            .ToListAsync();

        long totalIncome = income.Sum(
            i => i.AmountMonthlyCents
        );

        long totalExpenses = expenses.Sum(
            e => e.AmountMonthlyCents
        );

        long remaining = totalIncome - totalExpenses;

        decimal expensePercentage = totalIncome > 0
            ? Math.Round(
                (decimal)totalExpenses / totalIncome * 100,
                2
            )
            : 0;

        return new BudgetSummaryResponse
        {
            Income = income.Select(MapIncome).ToList(),
            Expenses = expenses.Select(MapExpense).ToList(),
            TotalIncomeCents = totalIncome,
            TotalExpensesCents = totalExpenses,
            RemainingCents = remaining,
            ExpensePercentage = expensePercentage,
            HasBudget = income.Count > 0 || expenses.Count > 0
        };
    }

    // GET: /api/budget

    [HttpGet]
    public async Task<ActionResult<BudgetSummaryResponse>>
        GetBudget()
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        return Ok(await BuildSummary(userId));
    }

    // ==========================================
    // INCOME OPERATIONS
    // ==========================================

    // GET: /api/budget/income

    [HttpGet("income")]
    public async Task<ActionResult<List<IncomeResponse>>>
        GetIncome()
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var income = await _context.UserIncome
            .AsNoTracking()
            .Where(i => i.UserId == userId)
            .OrderBy(i => i.IncomeId)
            .ToListAsync();

        return Ok(income.Select(MapIncome).ToList());
    }

    // POST: /api/budget/income

    [HttpPost("income")]
    public async Task<ActionResult<IncomeResponse>>
        CreateIncome(BudgetItemRequest request)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new
            {
                message = "Income name is required."
            });
        }

        var income = new UserIncome
        {
            UserId = userId,
            Name = request.Name.Trim(),
            AmountMonthlyCents =
                request.AmountMonthlyCents!.Value
        };

        _context.UserIncome.Add(income);

        await _context.SaveChangesAsync();

        return StatusCode(201, MapIncome(income));
    }

    // PUT: /api/budget/income/{id}

    [HttpPut("income/{id:long}")]
    public async Task<ActionResult<IncomeResponse>>
        UpdateIncome(long id, BudgetItemRequest request)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var income = await _context.UserIncome
            .FirstOrDefaultAsync(i =>
                i.IncomeId == id &&
                i.UserId == userId
            );

        if (income == null)
        {
            return NotFound(new
            {
                message = "Income record not found."
            });
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new
            {
                message = "Income name is required."
            });
        }

        income.Name = request.Name.Trim();

        income.AmountMonthlyCents =
            request.AmountMonthlyCents!.Value;

        await _context.SaveChangesAsync();

        return Ok(MapIncome(income));
    }

    // DELETE: /api/budget/income/{id}

    [HttpDelete("income/{id:long}")]
    public async Task<IActionResult> DeleteIncome(long id)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var income = await _context.UserIncome
            .FirstOrDefaultAsync(i =>
                i.IncomeId == id &&
                i.UserId == userId
            );

        if (income == null)
        {
            return NotFound(new
            {
                message = "Income record not found."
            });
        }

        _context.UserIncome.Remove(income);

        await _context.SaveChangesAsync();

        return NoContent();
    }

    // ==========================================
    // EXPENSE OPERATIONS
    // ==========================================

    // GET: /api/budget/expenses

    [HttpGet("expenses")]
    public async Task<ActionResult<List<ExpenseResponse>>>
        GetExpenses()
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var expenses = await _context.UserExpenses
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.ExpenseId)
            .ToListAsync();

        return Ok(expenses.Select(MapExpense).ToList());
    }

    // POST: /api/budget/expenses

    [HttpPost("expenses")]
    public async Task<ActionResult<ExpenseResponse>>
        CreateExpense(BudgetItemRequest request)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new
            {
                message = "Expense name is required."
            });
        }

        var expense = new UserExpense
        {
            UserId = userId,
            Name = request.Name.Trim(),
            AmountMonthlyCents =
                request.AmountMonthlyCents!.Value
        };

        _context.UserExpenses.Add(expense);

        await _context.SaveChangesAsync();

        return StatusCode(201, MapExpense(expense));
    }

    // PUT: /api/budget/expenses/{id}

    [HttpPut("expenses/{id:long}")]
    public async Task<ActionResult<ExpenseResponse>>
        UpdateExpense(long id, BudgetItemRequest request)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var expense = await _context.UserExpenses
            .FirstOrDefaultAsync(e =>
                e.ExpenseId == id &&
                e.UserId == userId
            );

        if (expense == null)
        {
            return NotFound(new
            {
                message = "Expense record not found."
            });
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new
            {
                message = "Expense name is required."
            });
        }

        expense.Name = request.Name.Trim();

        expense.AmountMonthlyCents =
            request.AmountMonthlyCents!.Value;

        await _context.SaveChangesAsync();

        return Ok(MapExpense(expense));
    }

    // DELETE: /api/budget/expenses/{id}

    [HttpDelete("expenses/{id:long}")]
    public async Task<IActionResult> DeleteExpense(long id)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var expense = await _context.UserExpenses
            .FirstOrDefaultAsync(e =>
                e.ExpenseId == id &&
                e.UserId == userId
            );

        if (expense == null)
        {
            return NotFound(new
            {
                message = "Expense record not found."
            });
        }

        _context.UserExpenses.Remove(expense);

        await _context.SaveChangesAsync();

        return NoContent();
    }

    // ==========================================
    // COMPLETE BUDGET REPORT
    // ==========================================

    // PUT: /api/budget

    [HttpPut]
    public async Task<ActionResult<BudgetSummaryResponse>>
        SaveBudget(BudgetReportRequest request)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        if (request.Income == null ||
            request.Expenses == null)
        {
            return BadRequest(new
            {
                message =
                    "Income and expenses must be provided."
            });
        }

        if (request.Income.Count > 100 ||
            request.Expenses.Count > 100)
        {
            return BadRequest(new
            {
                message =
                    "A report cannot contain more than " +
                    "100 income or expense records."
            });
        }

        if (request.Income.Any(i =>
                i == null ||
                string.IsNullOrWhiteSpace(i.Name) ||
                !i.AmountMonthlyCents.HasValue ||
                i.AmountMonthlyCents.Value < 0 ||
                i.AmountMonthlyCents.Value > 100000000000L
            ) ||
            request.Expenses.Any(e =>
                e == null ||
                string.IsNullOrWhiteSpace(e.Name) ||
                !e.AmountMonthlyCents.HasValue ||
                e.AmountMonthlyCents.Value < 0 ||
                e.AmountMonthlyCents.Value > 100000000000L
            ))
        {
            return BadRequest(new
            {
                message =
                    "Every budget item requires a valid " +
                    "name and monthly amount."
            });
        }

        var submittedIncomeIds = request.Income
            .Where(i => i.Id.HasValue)
            .Select(i => i.Id!.Value)
            .ToList();

        var submittedExpenseIds = request.Expenses
            .Where(e => e.Id.HasValue)
            .Select(e => e.Id!.Value)
            .ToList();

        if (submittedIncomeIds.Count !=
                submittedIncomeIds.Distinct().Count() ||
            submittedExpenseIds.Count !=
                submittedExpenseIds.Distinct().Count())
        {
            return BadRequest(new
            {
                message =
                    "Duplicate record IDs are not allowed."
            });
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        var existingIncome = await _context.UserIncome
            .Where(i => i.UserId == userId)
            .ToListAsync();

        var existingExpenses = await _context.UserExpenses
            .Where(e => e.UserId == userId)
            .ToListAsync();

        var incomeById = existingIncome.ToDictionary(
            i => i.IncomeId
        );

        var expensesById = existingExpenses.ToDictionary(
            e => e.ExpenseId
        );

        // Verify ownership before modifying any records.

        if (submittedIncomeIds.Any(
                id => !incomeById.ContainsKey(id)
            ) ||
            submittedExpenseIds.Any(
                id => !expensesById.ContainsKey(id)
            ))
        {
            return NotFound(new
            {
                message =
                    "One or more budget records were not found."
            });
        }

        // Remove existing records omitted from the report.

        var retainedIncomeIds =
            submittedIncomeIds.ToHashSet();

        var retainedExpenseIds =
            submittedExpenseIds.ToHashSet();

        _context.UserIncome.RemoveRange(
            existingIncome.Where(i =>
                !retainedIncomeIds.Contains(i.IncomeId)
            )
        );

        _context.UserExpenses.RemoveRange(
            existingExpenses.Where(e =>
                !retainedExpenseIds.Contains(e.ExpenseId)
            )
        );

        // Create or update income records.

        foreach (var item in request.Income)
        {
            if (item.Id.HasValue)
            {
                var income = incomeById[item.Id.Value];

                income.Name = item.Name.Trim();

                income.AmountMonthlyCents =
                    item.AmountMonthlyCents!.Value;
            }
            else
            {
                _context.UserIncome.Add(new UserIncome
                {
                    UserId = userId,
                    Name = item.Name.Trim(),
                    AmountMonthlyCents =
                        item.AmountMonthlyCents!.Value
                });
            }
        }

        // Create or update expense records.

        foreach (var item in request.Expenses)
        {
            if (item.Id.HasValue)
            {
                var expense = expensesById[item.Id.Value];

                expense.Name = item.Name.Trim();

                expense.AmountMonthlyCents =
                    item.AmountMonthlyCents!.Value;
            }
            else
            {
                _context.UserExpenses.Add(new UserExpense
                {
                    UserId = userId,
                    Name = item.Name.Trim(),
                    AmountMonthlyCents =
                        item.AmountMonthlyCents!.Value
                });
            }
        }

        await _context.SaveChangesAsync();

        var summary = await BuildSummary(userId);

        await transaction.CommitAsync();

        return Ok(summary);
    }

    // ==========================================
    // CLEAR COMPLETE BUDGET
    // ==========================================

    // DELETE: /api/budget

    [HttpDelete]
    public async Task<IActionResult> ClearBudget()
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        var income = await _context.UserIncome
            .Where(i => i.UserId == userId)
            .ToListAsync();

        var expenses = await _context.UserExpenses
            .Where(e => e.UserId == userId)
            .ToListAsync();

        _context.UserIncome.RemoveRange(income);

        _context.UserExpenses.RemoveRange(expenses);

        await _context.SaveChangesAsync();

        await transaction.CommitAsync();

        return NoContent();
    }
}
