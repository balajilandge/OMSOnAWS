using Microsoft.EntityFrameworkCore;
using Oms.Api.Data;
using Oms.Api.Dtos;
using Oms.Api.Models;

namespace Oms.Api.Services;

/// <summary>Thrown when a request breaks a business rule; mapped to HTTP 400 by the API.</summary>
public class BusinessRuleException(string message) : Exception(message);

public class OrderService(OmsDbContext db)
{
    private static readonly Dictionary<OrderStatus, OrderStatus[]> AllowedTransitions = new()
    {
        [OrderStatus.Pending] = [OrderStatus.Confirmed, OrderStatus.Cancelled],
        [OrderStatus.Confirmed] = [OrderStatus.Shipped, OrderStatus.Cancelled],
        [OrderStatus.Shipped] = [OrderStatus.Delivered],
        [OrderStatus.Delivered] = [],
        [OrderStatus.Cancelled] = [],
    };

    public static IReadOnlyList<OrderStatus> NextStatuses(OrderStatus current) => AllowedTransitions[current];

    public async Task<OrderDetailDto> CreateAsync(CreateOrderDto dto, CancellationToken ct)
    {
        var customer = await db.Customers.FindAsync([dto.CustomerId], ct)
            ?? throw new BusinessRuleException($"Customer {dto.CustomerId} does not exist.");

        // Merge duplicate product lines.
        var lines = dto.Items.GroupBy(i => i.ProductId)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(i => i.Quantity))).ToList();

        var productIds = lines.Select(l => l.ProductId).ToList();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var order = new Order
        {
            OrderNumber = $"ORD-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            CustomerId = customer.Id,
            ShippingAddress = string.IsNullOrWhiteSpace(dto.ShippingAddress) ? customer.Address : dto.ShippingAddress,
            Notes = dto.Notes,
        };

        foreach (var (productId, qty) in lines)
        {
            if (!products.TryGetValue(productId, out var product))
                throw new BusinessRuleException($"Product {productId} does not exist.");
            if (!product.IsActive)
                throw new BusinessRuleException($"Product {product.Sku} is not active.");
            if (product.StockQuantity < qty)
                throw new BusinessRuleException($"Insufficient stock for {product.Sku}: requested {qty}, available {product.StockQuantity}.");

            product.StockQuantity -= qty;
            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                Quantity = qty,
                UnitPrice = product.Price,
                LineTotal = product.Price * qty,
            });
        }

        order.TotalAmount = order.Items.Sum(i => i.LineTotal);
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return (await GetAsync(order.Id, ct))!;
    }

    public async Task<OrderDetailDto?> UpdateStatusAsync(int id, OrderStatus newStatus, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.Items).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return null;

        if (!AllowedTransitions[order.Status].Contains(newStatus))
            throw new BusinessRuleException($"Cannot change order status from {order.Status} to {newStatus}.");

        if (newStatus == OrderStatus.Cancelled)
        {
            foreach (var item in order.Items)
                item.Product!.StockQuantity += item.Quantity; // return stock
        }

        order.Status = newStatus;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public Task<OrderDetailDto?> GetAsync(int id, CancellationToken ct) =>
        db.Orders.AsNoTracking().Where(o => o.Id == id)
            .Select(o => new OrderDetailDto(o.Id, o.OrderNumber, o.CustomerId, o.Customer!.Name, o.Status, o.OrderDate,
                o.UpdatedAt, o.ShippingAddress, o.Notes, o.TotalAmount,
                o.Items.Select(i => new OrderItemDto(i.Id, i.ProductId, i.Product!.Sku, i.Product.Name, i.Quantity, i.UnitPrice, i.LineTotal)).ToList()))
            .FirstOrDefaultAsync(ct);
}
