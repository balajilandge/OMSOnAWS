using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Api.Data;
using Oms.Api.Dtos;
using Oms.Api.Models;

namespace Oms.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public class DashboardController(OmsDbContext db) : ControllerBase
{
    private const int LowStockThreshold = 10;

    [HttpGet]
    public async Task<DashboardDto> Get(CancellationToken ct)
    {
        var byStatus = await db.Orders.GroupBy(o => o.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);

        var revenue = await db.Orders.Where(o => o.Status != OrderStatus.Cancelled)
            .SumAsync(o => (decimal?)o.TotalAmount, ct) ?? 0m;

        var recent = await db.Orders.AsNoTracking().OrderByDescending(o => o.OrderDate).Take(5)
            .Select(o => new OrderSummaryDto(o.Id, o.OrderNumber, o.CustomerId, o.Customer!.Name, o.Status,
                o.OrderDate, o.TotalAmount, o.Items.Sum(i => i.Quantity)))
            .ToListAsync(ct);

        var statusMap = Enum.GetValues<OrderStatus>()
            .ToDictionary(s => s.ToString(), s => byStatus.FirstOrDefault(x => x.Key == s)?.Count ?? 0);

        return new DashboardDto(
            TotalOrders: statusMap.Values.Sum(),
            PendingOrders: statusMap[nameof(OrderStatus.Pending)],
            TotalRevenue: revenue,
            Customers: await db.Customers.CountAsync(ct),
            Products: await db.Products.CountAsync(ct),
            LowStockProducts: await db.Products.CountAsync(p => p.IsActive && p.StockQuantity < LowStockThreshold, ct),
            OrdersByStatus: statusMap,
            RecentOrders: recent);
    }
}
