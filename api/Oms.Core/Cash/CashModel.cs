using Microsoft.EntityFrameworkCore;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.Core.Tenancy;

namespace Oms.Core.Cash;

/// <summary>Customer cash account, opened when KYC is approved. <see cref="Reserved"/> = cash earmarked for buy orders and withdrawals.</summary>
public class CashAccount : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string Currency { get; set; } = "SAR";
    public decimal Balance { get; set; }
    public decimal Reserved { get; set; }
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = [];
    public List<CashTransaction> Transactions { get; set; } = [];

    public decimal Available => Balance - Reserved;
    public string AccountNumber => $"CA{Id:D8}";
}

public class CashTransaction : ITenantEntity
{
    public long Id { get; set; }
    public string TenantId { get; set; } = "";
    public int CashAccountId { get; set; }
    public CashTransactionType Type { get; set; }
    /// <summary>Signed: credits are positive, debits negative.</summary>
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Reference { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A deposit or withdrawal waiting for the ANB batch jobs.</summary>
public class CashRequest : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public int CashAccountId { get; set; }
    public CashAccount CashAccount { get; set; } = null!;
    public CashRequestType Type { get; set; }
    public decimal Amount { get; set; }
    public CashRequestStatus Status { get; set; } = CashRequestStatus.Pending;
    public string? BankReference { get; set; }
    public string? Iban { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }
}

public enum ReservationStatus { Active, Consumed, Released, Cancelled }

/// <summary>
/// Cash held for one buy order (from the Orders service). Also records cancellations that arrive before the order
/// itself (<see cref="ReservationStatus.Cancelled"/>), since events can arrive in any order.
/// </summary>
public class CashReservation : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public int OrderId { get; set; }
    public string OrderNumber { get; set; } = "";
    public int CustomerId { get; set; }
    public int? CashAccountId { get; set; }
    public decimal Amount { get; set; }
    public ReservationStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
}

public class CashDbContext(DbContextOptions<CashDbContext> options, ITenantContext? tenant = null) : OmsDbContextBase(options, tenant)
{
    public DbSet<CashAccount> CashAccounts => Set<CashAccount>();
    public DbSet<CashTransaction> CashTransactions => Set<CashTransaction>();
    public DbSet<CashRequest> CashRequests => Set<CashRequest>();
    public DbSet<CashReservation> Reservations => Set<CashReservation>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();

    protected override void ConfigureModel(ModelBuilder b)
    {
        b.Entity<CashAccount>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.CustomerId }).IsUnique();
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Ignore(x => x.Available);
            e.Ignore(x => x.AccountNumber);
        });
        b.Entity<CashTransaction>(e =>
        {
            e.HasOne<CashAccount>().WithMany(a => a.Transactions).HasForeignKey(x => x.CashAccountId);
            e.HasIndex(x => new { x.CashAccountId, x.CreatedAt });
        });
        b.Entity<CashRequest>(e =>
        {
            e.HasOne(x => x.CashAccount).WithMany().HasForeignKey(x => x.CashAccountId);
            e.Property(x => x.Iban).HasMaxLength(34);
            e.HasIndex(x => new { x.TenantId, x.Type, x.Status });
        });
        b.Entity<CashReservation>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique();
            e.Property(x => x.OrderNumber).HasMaxLength(20);
        });
        b.Entity<JobRun>(e =>
        {
            e.Property(x => x.JobName).HasMaxLength(50);
            e.Property(x => x.Message).HasMaxLength(2000);
            e.HasIndex(x => new { x.TenantId, x.StartedAt });
        });
    }
}

/// <summary>The one way balances change, shared by the Cash API, its event handlers and the ANB jobs.</summary>
public static class CashLedger
{
    public static void Post(CashAccount account, CashTransactionType type, decimal signedAmount, string reference, DateTime now)
    {
        account.Balance += signedAmount;
        account.Transactions.Add(new CashTransaction
        {
            TenantId = account.TenantId,
            CashAccountId = account.Id,
            Type = type,
            Amount = signedAmount,
            BalanceAfter = account.Balance,
            Reference = reference,
            CreatedAt = now,
        });
    }
}
