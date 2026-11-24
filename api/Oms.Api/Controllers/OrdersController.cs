using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Api.Data;
using Oms.Api.Dtos;
using Oms.Api.Models;
using Oms.Api.Services;

namespace Oms.Api.Controllers;

[ApiController]
[Route("api/orders")]
public class OrdersController(OmsDbContext db, OrderService orders) : ControllerBase
{
    [HttpGet]
    public async Task<List<OrderSummaryDto>> List([FromQuery] OrderStatus? status, [FromQuery] int? customerId,
        [FromQuery] string? search, CancellationToken ct)
    {
        var q = db.Orders.AsNoTracking();
        if (status is not null) q = q.Where(o => o.Status == status);
        if (customerId is not null) q = q.Where(o => o.CustomerId == customerId);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(o => o.OrderNumber.Contains(search) || o.Customer!.Name.Contains(search));

        return await q.OrderByDescending(o => o.OrderDate)
            .Select(o => new OrderSummaryDto(o.Id, o.OrderNumber, o.CustomerId, o.Customer!.Name, o.Status,
                o.OrderDate, o.TotalAmount, o.Items.Sum(i => i.Quantity)))
            .ToListAsync(ct);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderDetailDto>> Get(int id, CancellationToken ct)
    {
        var o = await orders.GetAsync(id, ct);
        return o is null ? NotFound() : o;
    }

    [HttpGet("{id:int}/next-statuses")]
    public async Task<ActionResult<IReadOnlyList<OrderStatus>>> NextStatuses(int id, CancellationToken ct)
    {
        var status = await db.Orders.Where(o => o.Id == id).Select(o => (OrderStatus?)o.Status).FirstOrDefaultAsync(ct);
        return status is null ? NotFound() : Ok(OrderService.NextStatuses(status.Value));
    }

    [HttpPost]
    public async Task<ActionResult<OrderDetailDto>> Create(CreateOrderDto dto, CancellationToken ct)
    {
        var created = await orders.CreateAsync(dto, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}/status")]
    public async Task<ActionResult<OrderDetailDto>> UpdateStatus(int id, UpdateOrderStatusDto dto, CancellationToken ct)
    {
        var updated = await orders.UpdateStatusAsync(id, dto.Status, ct);
        return updated is null ? NotFound() : updated;
    }
}
