using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Api.Data;
using Oms.Api.Dtos;
using Oms.Api.Models;

namespace Oms.Api.Controllers;

[ApiController]
[Route("api/customers")]
public class CustomersController(OmsDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<List<CustomerDto>> List([FromQuery] string? search, CancellationToken ct)
    {
        var q = db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(c => c.Name.Contains(search) || c.Email.Contains(search));
        return await q.OrderBy(c => c.Name)
            .Select(c => new CustomerDto(c.Id, c.Name, c.Email, c.Phone, c.Address, c.CreatedAt, c.Orders.Count))
            .ToListAsync(ct);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CustomerDto>> Get(int id, CancellationToken ct)
    {
        var c = await db.Customers.AsNoTracking().Where(x => x.Id == id)
            .Select(c => new CustomerDto(c.Id, c.Name, c.Email, c.Phone, c.Address, c.CreatedAt, c.Orders.Count))
            .FirstOrDefaultAsync(ct);
        return c is null ? NotFound() : c;
    }

    [HttpPost]
    public async Task<ActionResult<CustomerDto>> Create(CustomerUpsertDto dto, CancellationToken ct)
    {
        if (await db.Customers.AnyAsync(c => c.Email == dto.Email, ct))
            return Problem(statusCode: 409, title: $"A customer with email {dto.Email} already exists.");

        var c = new Customer { Name = dto.Name, Email = dto.Email, Phone = dto.Phone, Address = dto.Address };
        db.Customers.Add(c);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = c.Id },
            new CustomerDto(c.Id, c.Name, c.Email, c.Phone, c.Address, c.CreatedAt, 0));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, CustomerUpsertDto dto, CancellationToken ct)
    {
        var c = await db.Customers.FindAsync([id], ct);
        if (c is null) return NotFound();
        if (await db.Customers.AnyAsync(x => x.Email == dto.Email && x.Id != id, ct))
            return Problem(statusCode: 409, title: $"A customer with email {dto.Email} already exists.");

        c.Name = dto.Name; c.Email = dto.Email; c.Phone = dto.Phone; c.Address = dto.Address;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var c = await db.Customers.FindAsync([id], ct);
        if (c is null) return NotFound();
        if (await db.Orders.AnyAsync(o => o.CustomerId == id, ct))
            return Problem(statusCode: 409, title: "Customer has orders and cannot be deleted.");
        db.Customers.Remove(c);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
