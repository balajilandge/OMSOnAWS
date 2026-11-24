using System.ComponentModel.DataAnnotations;
using Oms.Api.Models;

namespace Oms.Api.Dtos;

public record CustomerDto(int Id, string Name, string Email, string? Phone, string? Address, DateTime CreatedAt, int OrderCount);

public record CustomerUpsertDto(
    [Required, MaxLength(200)] string Name,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [MaxLength(50)] string? Phone,
    [MaxLength(500)] string? Address);

public record ProductDto(int Id, string Sku, string Name, string? Description, decimal Price, int StockQuantity, bool IsActive);

public record ProductUpsertDto(
    [Required, MaxLength(50)] string Sku,
    [Required, MaxLength(200)] string Name,
    [MaxLength(1000)] string? Description,
    [Range(0, 1_000_000)] decimal Price,
    [Range(0, int.MaxValue)] int StockQuantity,
    bool IsActive = true);

public record OrderItemDto(int Id, int ProductId, string ProductSku, string ProductName, int Quantity, decimal UnitPrice, decimal LineTotal);

public record OrderSummaryDto(int Id, string OrderNumber, int CustomerId, string CustomerName, OrderStatus Status, DateTime OrderDate, decimal TotalAmount, int ItemCount);

public record OrderDetailDto(int Id, string OrderNumber, int CustomerId, string CustomerName, OrderStatus Status, DateTime OrderDate,
    DateTime? UpdatedAt, string? ShippingAddress, string? Notes, decimal TotalAmount, List<OrderItemDto> Items);

public record CreateOrderItemDto([Range(1, int.MaxValue)] int ProductId, [Range(1, 10_000)] int Quantity);

public record CreateOrderDto(
    [Range(1, int.MaxValue)] int CustomerId,
    [MaxLength(500)] string? ShippingAddress,
    [MaxLength(1000)] string? Notes,
    [Required, MinLength(1)] List<CreateOrderItemDto> Items);

public record UpdateOrderStatusDto([Required] OrderStatus Status);

public record DashboardDto(int TotalOrders, int PendingOrders, decimal TotalRevenue, int Customers, int Products, int LowStockProducts,
    Dictionary<string, int> OrdersByStatus, List<OrderSummaryDto> RecentOrders);
