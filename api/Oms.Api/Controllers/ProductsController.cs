using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Api.Data;
using Oms.Api.Dtos;
using Oms.Api.Models;

namespace Oms.Api.Controllers;

[ApiController]
[Route("api/products")]
public class ProductsController(OmsDbContext db) : ControllerBase
{
    private static ProductDto ToDto(Product p) => new(p.Id, p.Sku, p.Name, p.Description, p.Price, p.StockQuantity, p.IsActive);

    [HttpGet]
    public async Task<List<ProductDto>> List([FromQuery] string? search, [FromQuery] bool activeOnly = false, CancellationToken ct = default)
    {
        var q = db.Products.AsNoTracking();
        if (activeOnly) q = q.Where(p => p.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(p => p.Name.Contains(search) || p.Sku.Contains(search));
        return (await q.OrderBy(p => p.Name).ToListAsync(ct)).Select(ToDto).ToList();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProductDto>> Get(int id, CancellationToken ct)
    {
        var p = await db.Products.FindAsync([id], ct);
        return p is null ? NotFound() : ToDto(p);
    }

    [HttpPost]
    public async Task<ActionResult<ProductDto>> Create(ProductUpsertDto dto, CancellationToken ct)
    {
        if (await db.Products.AnyAsync(p => p.Sku == dto.Sku, ct))
            return Problem(statusCode: 409, title: $"SKU {dto.Sku} already exists.");

        var p = new Product
        {
            Sku = dto.Sku, Name = dto.Name, Description = dto.Description,
            Price = dto.Price, StockQuantity = dto.StockQuantity, IsActive = dto.IsActive
        };
        db.Products.Add(p);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = p.Id }, ToDto(p));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, ProductUpsertDto dto, CancellationToken ct)
    {
        var p = await db.Products.FindAsync([id], ct);
        if (p is null) return NotFound();
        if (await db.Products.AnyAsync(x => x.Sku == dto.Sku && x.Id != id, ct))
            return Problem(statusCode: 409, title: $"SKU {dto.Sku} already exists.");

        p.Sku = dto.Sku; p.Name = dto.Name; p.Description = dto.Description;
        p.Price = dto.Price; p.StockQuantity = dto.StockQuantity; p.IsActive = dto.IsActive;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var p = await db.Products.FindAsync([id], ct);
        if (p is null) return NotFound();
        if (await db.OrderItems.AnyAsync(i => i.ProductId == id, ct))
            return Problem(statusCode: 409, title: "Product is used in orders; deactivate it instead.");
        db.Products.Remove(p);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
