using Microsoft.EntityFrameworkCore;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.Core.Tenancy;

namespace Oms.Core.Orders;

/// <summary>A customer allowed to trade (created when KYC is approved). Id = the customer id issued by the Auth service.</summary>
public class Customer : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public string FullName { get; set; } = "";
    public DateTime ApprovedAt { get; set; } = DateTime.UtcNow;
}

public class Fund : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Currency { get; set; } = "SAR";
    public decimal Nav { get; set; }
    public DateOnly NavDate { get; set; }
    public decimal MinInvestment { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Buy orders carry a cash <see cref="Amount"/>; sell orders carry <see cref="Units"/>. APX sync fills in the rest at execution.</summary>
public class FundOrder : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int FundId { get; set; }
    public Fund Fund { get; set; } = null!;
    public OrderSide Side { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Units { get; set; }
    public decimal? Nav { get; set; }
    public FundOrderStatus Status { get; set; } = FundOrderStatus.Pending;
    public string? StatusReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExecutedAt { get; set; }

    public string OrderNumber => $"FO{Id:D6}";
}

public class Holding : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public int CustomerId { get; set; }
    public int FundId { get; set; }
    public Fund Fund { get; set; } = null!;
    public decimal Units { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public class OrdersDbContext(DbContextOptions<OrdersDbContext> options, ITenantContext? tenant = null) : OmsDbContextBase(options, tenant)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Fund> Funds => Set<Fund>();
    public DbSet<FundOrder> FundOrders => Set<FundOrder>();
    public DbSet<Holding> Holdings => Set<Holding>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();
    public DbSet<OrderSaga> OrderSagas => Set<OrderSaga>();
    public DbSet<OrderSagaStep> OrderSagaSteps => Set<OrderSagaStep>();

    protected override void ConfigureModel(ModelBuilder b)
    {
        b.Entity<Customer>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.FullName).HasMaxLength(200);
        });
        b.Entity<Fund>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Nav).HasPrecision(18, 4);
        });
        b.Entity<FundOrder>(e =>
        {
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Fund).WithMany().HasForeignKey(x => x.FundId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Units).HasPrecision(18, 4);
            e.Property(x => x.Nav).HasPrecision(18, 4);
            e.Property(x => x.StatusReason).HasMaxLength(500);
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.Ignore(x => x.OrderNumber);
        });
        b.Entity<Holding>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.CustomerId, x.FundId }).IsUnique();
            e.HasOne(x => x.Fund).WithMany().HasForeignKey(x => x.FundId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Units).HasPrecision(18, 4);
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        b.Entity<JobRun>(e =>
        {
            e.Property(x => x.JobName).HasMaxLength(50);
            e.Property(x => x.Message).HasMaxLength(2000);
            e.HasIndex(x => new { x.TenantId, x.StartedAt });
        });
        b.Entity<OrderSaga>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.DeadlineAt });
            e.HasIndex(x => new { x.TenantId, x.State });
            e.Property(x => x.OrderNumber).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.Ignore(x => x.IsFinished);
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.SagaId);
        });
        b.Entity<OrderSagaStep>(e =>
        {
            e.Property(x => x.Step).HasMaxLength(50);
            e.Property(x => x.Detail).HasMaxLength(500);
        });
    }
}

public static class Trading
{
    /// <summary>Executes a pending order at the fund's current NAV and returns the cash amount to settle.</summary>
    public static decimal Execute(FundOrder order, Holding holding, DateTime now)
    {
        if (order.Status != FundOrderStatus.Pending) throw new BusinessRuleException($"Order {order.OrderNumber} is not pending.");
        var nav = order.Fund.Nav;
        if (order.Side == OrderSide.Buy)
        {
            order.Units = Math.Round(order.Amount!.Value / nav, 4, MidpointRounding.ToZero);
            holding.Units += order.Units.Value;
        }
        else
        {
            var units = order.Units!.Value;
            if (holding.Units < units) throw new BusinessRuleException($"Order {order.OrderNumber}: not enough units.");
            order.Amount = Math.Round(units * nav, 2, MidpointRounding.ToZero);
            holding.Units -= units;
        }
        order.Nav = nav;
        order.Status = FundOrderStatus.Executed;
        order.ExecutedAt = now;
        return order.Amount!.Value;
    }
}

public static class OrdersReferenceData
{
    private static readonly Dictionary<string, Fund[]> FundsByTenant = new()
    {
        ["ALC"] =
        [
            new() { Code = "ALSEQ", Name = "Alpha Saudi Equity Fund", Category = "Equity", Nav = 12.4500m, MinInvestment = 1000 },
            new() { Code = "ALMUR", Name = "Alpha SAR Murabaha Fund", Category = "Money Market", Nav = 10.0820m, MinInvestment = 500 },
            new() { Code = "ALGCC", Name = "Alpha GCC Income Fund", Category = "Fixed Income", Nav = 9.8710m, MinInvestment = 1000 },
            new() { Code = "ALSUK", Name = "Alpha Global Sukuk Fund", Category = "Sukuk", Nav = 11.2030m, MinInvestment = 2000 },
            new() { Code = "ALBAL", Name = "Alpha Balanced Growth Fund", Category = "Multi-Asset", Nav = 15.6600m, MinInvestment = 1000 },
        ],
        ["ARC"] =
        [
            new() { Code = "ARSEQ", Name = "ARC Saudi Equity Fund", Category = "Equity", Nav = 18.2300m, MinInvestment = 1000 },
            new() { Code = "ARMUR", Name = "ARC SAR Murabaha Fund", Category = "Money Market", Nav = 10.4410m, MinInvestment = 500 },
            new() { Code = "ARSUK", Name = "ARC Sukuk Income Fund", Category = "Sukuk", Nav = 10.9120m, MinInvestment = 1000 },
            new() { Code = "ARGRW", Name = "ARC GCC Growth Fund", Category = "Equity", Nav = 14.0750m, MinInvestment = 2000 },
        ],
    };

    /// <summary>Adds the tenant's starting fund list if missing. The tenant context must be set to <paramref name="tenant"/>.</summary>
    public static async Task<string?> SeedFundsAsync(OrdersDbContext db, string tenant)
    {
        if (!FundsByTenant.TryGetValue(tenant, out var funds)) return null;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var existing = await db.Funds.Select(f => f.Code).ToListAsync();
        var added = funds.Where(f => !existing.Contains(f.Code)).ToList();
        foreach (var f in added)
            db.Funds.Add(new Fund { TenantId = tenant, Code = f.Code, Name = f.Name, Category = f.Category, Nav = f.Nav, NavDate = today, MinInvestment = f.MinInvestment });
        await db.SaveChangesAsync();
        return added.Count == 0 ? null : "funds " + string.Join(", ", added.Select(f => f.Code));
    }
}
