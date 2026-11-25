namespace Oms.Core.Domain;

public enum UserRole { Customer, BackOffice }
public enum KycStatus { NotSubmitted, Pending, Approved, Rejected }
public enum KycApplicationStatus { Pending, Approved, Rejected }
public enum CashRequestType { Deposit, Withdrawal }
public enum CashRequestStatus { Pending, Completed, Rejected }
public enum CashTransactionType { Deposit, Withdrawal, OrderBuy, OrderSell }
public enum OrderSide { Buy, Sell }
public enum FundOrderStatus { Pending, Executed, Cancelled }
public enum JobRunStatus { Running, Succeeded, Failed }

/// <summary>A login: either a customer (linked to <see cref="Customer"/>) or a back-office user.</summary>
public class AppUser
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string FullName { get; set; } = "";
    public UserRole Role { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public class Customer
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public KycStatus KycStatus { get; set; } = KycStatus.NotSubmitted;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public CashAccount? CashAccount { get; set; }
    public List<KycApplication> KycApplications { get; set; } = [];

    public string CustomerNumber => $"C{Id:D6}";
}

public class KycApplication
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string NationalId { get; set; } = "";
    public DateOnly DateOfBirth { get; set; }
    public string Nationality { get; set; } = "";
    public string Address { get; set; } = "";
    public string Occupation { get; set; } = "";
    public string SourceOfFunds { get; set; } = "";
    public decimal AnnualIncome { get; set; }
    public KycApplicationStatus Status { get; set; } = KycApplicationStatus.Pending;
    public string? ReviewNotes { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
}

/// <summary>Customer cash account. <see cref="Reserved"/> holds cash earmarked for pending buy orders and withdrawals.</summary>
public class CashAccount
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Currency { get; set; } = "SAR";
    public decimal Balance { get; set; }
    public decimal Reserved { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public List<CashTransaction> Transactions { get; set; } = [];

    public decimal Available => Balance - Reserved;
    public string AccountNumber => $"CA{Id:D8}";
}

public class CashTransaction
{
    public long Id { get; set; }
    public int CashAccountId { get; set; }
    public CashTransactionType Type { get; set; }
    /// <summary>Signed: credits are positive, debits negative.</summary>
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Reference { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A deposit or withdrawal waiting for the ANB batch jobs.</summary>
public class CashRequest
{
    public int Id { get; set; }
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

public class Fund
{
    public int Id { get; set; }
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
public class FundOrder
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int FundId { get; set; }
    public Fund Fund { get; set; } = null!;
    public OrderSide Side { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Units { get; set; }
    public decimal? Nav { get; set; }
    public FundOrderStatus Status { get; set; } = FundOrderStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExecutedAt { get; set; }

    public string OrderNumber => $"FO{Id:D6}";
}

public class Holding
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int FundId { get; set; }
    public Fund Fund { get; set; } = null!;
    public decimal Units { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>One execution of a batch job (written by the ECS jobs, shown in the back office).</summary>
public class JobRun
{
    public int Id { get; set; }
    public string JobName { get; set; } = "";
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public JobRunStatus Status { get; set; } = JobRunStatus.Running;
    public int ItemsProcessed { get; set; }
    public string? Message { get; set; }
}

public class BusinessRuleException(string message) : Exception(message);
