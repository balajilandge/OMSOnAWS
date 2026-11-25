using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.ServiceDefaults;

namespace Oms.Cash.Api.Controllers;

public record DepositRequest([Range(1, 10_000_000)] decimal Amount, [Required, MaxLength(100)] string BankReference);
public record WithdrawalRequest([Range(1, 10_000_000)] decimal Amount, [Required, RegularExpression("^[A-Z]{2}[0-9A-Z]{13,32}$", ErrorMessage = "Enter a valid IBAN (e.g. SA0380000000608010167519).")] string Iban);

public record CashAccountDto(int Id, string AccountNumber, string Currency, decimal Balance, decimal Reserved, decimal Available);
public record CashTransactionDto(long Id, CashTransactionType Type, decimal Amount, decimal BalanceAfter, string Reference, DateTime CreatedAt);
public record CashRequestDto(
    int Id, string AccountNumber, string? CustomerName, CashRequestType Type, decimal Amount, CashRequestStatus Status,
    string? BankReference, string? Iban, string? Notes, DateTime CreatedAt, DateTime? ProcessedAt);
public record MyCashDto(CashAccountDto Account, IEnumerable<CashTransactionDto> Transactions, IEnumerable<CashRequestDto> Requests);

[ApiController]
[Route("api/cash")]
public class CashController(OmsDbContext db) : ControllerBase
{
    // ---------- Customer ----------

    [HttpGet("me"), Authorize(Policies.Customer)]
    public async Task<MyCashDto> Mine()
    {
        var account = await MyAccount();
        var txs = await db.CashTransactions.Where(t => t.CashAccountId == account.Id)
            .OrderByDescending(t => t.Id).Take(50)
            .Select(t => new CashTransactionDto(t.Id, t.Type, t.Amount, t.BalanceAfter, t.Reference, t.CreatedAt)).ToListAsync();
        var requests = await db.CashRequests.Where(r => r.CashAccountId == account.Id)
            .OrderByDescending(r => r.Id).Take(50).ToListAsync();
        return new MyCashDto(ToDto(account), txs, requests.Select(r => ToDto(r, account, null)));
    }

    /// <summary>Customer tells us they transferred money to their ANB virtual account; the ANB deposit job confirms it.</summary>
    [HttpPost("me/deposits"), Authorize(Policies.Customer)]
    public async Task<CashRequestDto> Deposit(DepositRequest req)
    {
        var account = await MyAccount();
        var r = new CashRequest { CashAccountId = account.Id, Type = CashRequestType.Deposit, Amount = req.Amount, BankReference = req.BankReference.Trim() };
        db.CashRequests.Add(r);
        await db.SaveChangesAsync();
        return ToDto(r, account, null);
    }

    /// <summary>Reserves the amount now; the ANB withdrawals job pays it out.</summary>
    [HttpPost("me/withdrawals"), Authorize(Policies.Customer)]
    public async Task<CashRequestDto> Withdraw(WithdrawalRequest req)
    {
        var account = await MyAccount();
        if (req.Amount > account.Available)
            throw new BusinessRuleException($"Insufficient available cash ({account.Available:N2} {account.Currency}).");
        account.Reserved += req.Amount;
        var r = new CashRequest { CashAccountId = account.Id, Type = CashRequestType.Withdrawal, Amount = req.Amount, Iban = req.Iban };
        db.CashRequests.Add(r);
        await db.SaveChangesAsync();
        return ToDto(r, account, null);
    }

    // ---------- Back office ----------

    [HttpGet("requests"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<CashRequestDto>> Requests([FromQuery] CashRequestType? type, [FromQuery] CashRequestStatus? status)
    {
        var q = db.CashRequests.Include(r => r.CashAccount).ThenInclude(a => a.Customer).AsQueryable();
        if (type is not null) q = q.Where(r => r.Type == type);
        if (status is not null) q = q.Where(r => r.Status == status);
        var list = await q.OrderByDescending(r => r.Id).Take(300).ToListAsync();
        return list.Select(r => ToDto(r, r.CashAccount, r.CashAccount.Customer.FullName));
    }

    private async Task<CashAccount> MyAccount()
    {
        var customerId = User.CustomerId();
        return await db.CashAccounts.FirstOrDefaultAsync(a => a.CustomerId == customerId)
            ?? throw new BusinessRuleException("Your cash account opens once your KYC is approved.");
    }

    private static CashAccountDto ToDto(CashAccount a) => new(a.Id, a.AccountNumber, a.Currency, a.Balance, a.Reserved, a.Available);

    private static CashRequestDto ToDto(CashRequest r, CashAccount a, string? customerName) => new(
        r.Id, a.AccountNumber, customerName, r.Type, r.Amount, r.Status, r.BankReference, r.Iban, r.Notes, r.CreatedAt, r.ProcessedAt);
}
