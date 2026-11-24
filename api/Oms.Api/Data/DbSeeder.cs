using Microsoft.EntityFrameworkCore;
using Oms.Api.Models;

namespace Oms.Api.Data;

/// <summary>Seeds sample data when the database is empty.</summary>
public static class DbSeeder
{
    public static async Task SeedAsync(OmsDbContext db)
    {
        if (await db.Customers.AnyAsync()) return;

        var customers = new List<Customer>
        {
            new() { Name = "Acme Corporation", Email = "orders@acme.example", Phone = "+1-555-0100", Address = "100 Main St, Springfield" },
            new() { Name = "Globex Ltd", Email = "purchasing@globex.example", Phone = "+1-555-0101", Address = "42 Industrial Way, Shelbyville" },
            new() { Name = "Initech", Email = "procurement@initech.example", Phone = "+1-555-0102", Address = "7 Office Park, Austin" },
        };

        var products = new List<Product>
        {
            new() { Sku = "LAP-001", Name = "Laptop Pro 14", Description = "14-inch business laptop", Price = 1299.00m, StockQuantity = 25 },
            new() { Sku = "MON-027", Name = "27\" 4K Monitor", Description = "IPS, USB-C", Price = 399.99m, StockQuantity = 40 },
            new() { Sku = "KEY-100", Name = "Mechanical Keyboard", Description = "Tenkeyless, brown switches", Price = 89.50m, StockQuantity = 120 },
            new() { Sku = "MOU-200", Name = "Wireless Mouse", Description = "Ergonomic, Bluetooth", Price = 39.99m, StockQuantity = 200 },
            new() { Sku = "DOC-300", Name = "USB-C Dock", Description = "Dual display, 100W PD", Price = 179.00m, StockQuantity = 15 },
        };

        db.Customers.AddRange(customers);
        db.Products.AddRange(products);
        await db.SaveChangesAsync();

        Order MakeOrder(string number, Customer c, OrderStatus status, int daysAgo, params (Product p, int qty)[] lines)
        {
            var o = new Order
            {
                OrderNumber = number,
                CustomerId = c.Id,
                Status = status,
                OrderDate = DateTime.UtcNow.AddDays(-daysAgo),
                ShippingAddress = c.Address,
            };
            foreach (var (p, qty) in lines)
            {
                o.Items.Add(new OrderItem { ProductId = p.Id, Quantity = qty, UnitPrice = p.Price, LineTotal = p.Price * qty });
                if (status != OrderStatus.Cancelled) p.StockQuantity -= qty;
            }
            o.TotalAmount = o.Items.Sum(i => i.LineTotal);
            return o;
        }

        db.Orders.AddRange(
            MakeOrder("ORD-SEED-0001", customers[0], OrderStatus.Delivered, 10, (products[0], 2), (products[1], 2)),
            MakeOrder("ORD-SEED-0002", customers[1], OrderStatus.Shipped, 4, (products[2], 10), (products[3], 10)),
            MakeOrder("ORD-SEED-0003", customers[2], OrderStatus.Pending, 1, (products[4], 3)),
            MakeOrder("ORD-SEED-0004", customers[0], OrderStatus.Cancelled, 6, (products[3], 5)));

        await db.SaveChangesAsync();
    }
}
