namespace Oms.Core.Domain;

/// <summary>Cash and holding movements shared by the APIs and the batch jobs, so balances change in exactly one way.</summary>
public static class Trading
{
    public static void Post(CashAccount account, CashTransactionType type, decimal signedAmount, string reference, DateTime now)
    {
        account.Balance += signedAmount;
        account.Transactions.Add(new CashTransaction
        {
            CashAccountId = account.Id,
            Type = type,
            Amount = signedAmount,
            BalanceAfter = account.Balance,
            Reference = reference,
            CreatedAt = now,
        });
    }

    /// <summary>Executes a pending order at the fund's current NAV.</summary>
    public static void Execute(FundOrder order, CashAccount account, Holding holding, DateTime now)
    {
        if (order.Status != FundOrderStatus.Pending) throw new BusinessRuleException($"Order {order.OrderNumber} is not pending.");
        var nav = order.Fund.Nav;

        if (order.Side == OrderSide.Buy)
        {
            var amount = order.Amount!.Value;
            order.Units = Math.Round(amount / nav, 4, MidpointRounding.ToZero);
            account.Reserved -= amount;
            Post(account, CashTransactionType.OrderBuy, -amount, order.OrderNumber, now);
            holding.Units += order.Units.Value;
        }
        else
        {
            var units = order.Units!.Value;
            if (holding.Units < units) throw new BusinessRuleException($"Order {order.OrderNumber}: not enough units.");
            order.Amount = Math.Round(units * nav, 2, MidpointRounding.ToZero);
            holding.Units -= units;
            Post(account, CashTransactionType.OrderSell, order.Amount.Value, order.OrderNumber, now);
        }

        order.Nav = nav;
        order.Status = FundOrderStatus.Executed;
        order.ExecutedAt = now;
    }
}
