using Oms.Core.Tenancy;

namespace Oms.Core.Domain;

public enum UserRole { Customer, BackOffice }
public enum KycStatus { NotSubmitted, Pending, Approved, Rejected }
public enum KycApplicationStatus { Pending, Approved, Rejected }
public enum CashRequestType { Deposit, Withdrawal }
public enum CashRequestStatus { Pending, Completed, Rejected }
public enum CashTransactionType { Deposit, Withdrawal, OrderBuy, OrderSell }
public enum OrderSide { Buy, Sell }

/// <summary>
/// Buy orders start as <see cref="AwaitingCash"/> until the Cash service confirms the reservation (then
/// <see cref="Pending"/>) or turns it down (<see cref="Rejected"/>). Sell orders start as <see cref="Pending"/>.
/// <see cref="Failed"/> = executed, but the cash settlement failed and the order saga undid the execution.
/// </summary>
public enum FundOrderStatus { AwaitingCash, Pending, Executed, Cancelled, Rejected, Failed }

public enum JobRunStatus { Running, Succeeded, Failed }

/// <summary>One execution of a batch job for one tenant (written by the ECS jobs, shown in that tenant's back office).</summary>
public class JobRun : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public string JobName { get; set; } = "";
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public JobRunStatus Status { get; set; } = JobRunStatus.Running;
    public int ItemsProcessed { get; set; }
    public string? Message { get; set; }
}

public class BusinessRuleException(string message) : Exception(message);
