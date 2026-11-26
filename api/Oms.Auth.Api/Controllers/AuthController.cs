using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Oms.Core.Auth;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Tenancy;
using Oms.ServiceDefaults;

namespace Oms.Auth.Api.Controllers;

public record RegisterRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [MaxLength(50)] string? Phone,
    [Required, MinLength(8), MaxLength(100)] string Password);

public record LoginRequest([Required] string Email, [Required] string Password);

public record CreateBackOfficeUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MinLength(8), MaxLength(100)] string Password);

public record UserDto(int Id, string Email, string FullName, UserRole Role, string Tenant, int? CustomerId, string? CustomerNumber, KycStatus? KycStatus);
public record AuthResponse(string Token, DateTime ExpiresAt, UserDto User);
public record TenantDto(string Code, string Name);

/// <summary>Logins for every tenant. Users are scoped to the tenant of the portal they use (X-Oms-Tenant / token).</summary>
[ApiController]
[Route("api/auth")]
public class AuthController(AuthDbContext db, JwtOptions jwt, IEventPublisher events, ITenantContext tenant) : ControllerBase
{
    /// <summary>The tenant this request is for (from the portal URL).</summary>
    [HttpGet("tenant"), AllowAnonymous]
    public TenantDto CurrentTenant()
    {
        var t = Tenants.Find(tenant.Tenant)!;
        return new TenantDto(t.Code, t.Name);
    }

    /// <summary>Customer self-registration (the onboarding app's first step). Raises CustomerRegistered for the KYC service.</summary>
    [HttpPost("register"), AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email) || await db.Customers.AnyAsync(c => c.Email == email))
            return Conflict(new ProblemDetails { Status = 409, Title = "An account with this email already exists." });

        // The event needs the generated customer id, so save twice inside one transaction (user + event, or neither).
        var hash = PasswordHasher.Hash(req.Password);
        var (user, customer) = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync();
            var customer = new Customer { FullName = req.FullName.Trim(), Email = email, Phone = req.Phone?.Trim() };
            var user = new AppUser
            {
                Email = email, FullName = customer.FullName, Role = UserRole.Customer,
                Customer = customer, PasswordHash = hash, LastLoginAt = DateTime.UtcNow,
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            events.Publish(new CustomerRegistered(customer.Id, customer.FullName, customer.Email, customer.Phone));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return (user, customer);
        });
        return Ok(Issue(user, customer));
    }

    [HttpPost("login"), AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await db.Users.Include(u => u.Customer).FirstOrDefaultAsync(u => u.Email == email);
        if (user is null || !PasswordHasher.Verify(req.Password, user.PasswordHash))
            return Unauthorized(new ProblemDetails { Status = 401, Title = "Invalid email or password." });

        user.LastLoginAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(Issue(user, user.Customer));
    }

    [HttpGet("me"), Authorize]
    public async Task<ActionResult<UserDto>> Me()
    {
        var id = User.UserId();
        var user = await db.Users.Include(u => u.Customer).FirstOrDefaultAsync(u => u.Id == id);
        return user is null ? NotFound() : ToDto(user, user.Customer);
    }

    [HttpGet("users"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<UserDto>> BackOfficeUsers() =>
        (await db.Users.Where(u => u.Role == UserRole.BackOffice).OrderBy(u => u.FullName).ToListAsync())
            .Select(u => ToDto(u, null));

    [HttpPost("users"), Authorize(Policies.BackOffice)]
    public async Task<ActionResult<UserDto>> CreateBackOfficeUser(CreateBackOfficeUserRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email))
            return Conflict(new ProblemDetails { Status = 409, Title = "A user with this email already exists." });
        var user = new AppUser { Email = email, FullName = req.FullName.Trim(), Role = UserRole.BackOffice, PasswordHash = PasswordHasher.Hash(req.Password) };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return ToDto(user, null);
    }

    private static UserDto ToDto(AppUser u, Customer? c) =>
        new(u.Id, u.Email, u.FullName, u.Role, u.TenantId, u.CustomerId, c?.CustomerNumber, c?.KycStatus);

    private AuthResponse Issue(AppUser user, Customer? customer)
    {
        var expires = DateTime.UtcNow.AddMinutes(jwt.LifetimeMinutes);
        var claims = new Dictionary<string, object>
        {
            [OmsClaims.UserId] = user.Id.ToString(),
            [OmsClaims.Tenant] = user.TenantId,
            [OmsClaims.Email] = user.Email,
            [OmsClaims.Name] = user.FullName,
            [OmsClaims.Role] = user.Role.ToString(),
        };
        if (user.CustomerId is int cid) claims[OmsClaims.CustomerId] = cid.ToString();

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(jwt.Key(), SecurityAlgorithms.HmacSha256),
        });
        return new AuthResponse(token, expires, ToDto(user, customer));
    }
}
