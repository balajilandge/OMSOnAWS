using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Oms.Auth.Api;
using Oms.Core.Auth;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Tenancy;
using Oms.ServiceDefaults;

namespace Oms.Auth.Api.Controllers;

public static class PhoneFormat
{
    /// <summary>E.164, e.g. +966501234567.</summary>
    public const string Pattern = @"^\+[1-9]\d{7,14}$";
    public const string Message = "Enter the mobile number in international format, e.g. +966501234567.";
}

public record RegisterRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, RegularExpression(PhoneFormat.Pattern, ErrorMessage = PhoneFormat.Message)] string Phone,
    [Required, MinLength(8), MaxLength(100)] string Password);

public record LoginRequest([Required] string Email, [Required] string Password);
public record VerifyOtpRequest([Required] Guid ChallengeId, [Required, RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")] string Code);
public record ResendOtpRequest([Required] Guid ChallengeId);

public record CreateBackOfficeUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, RegularExpression(PhoneFormat.Pattern, ErrorMessage = PhoneFormat.Message)] string Phone,
    [Required, MinLength(8), MaxLength(100)] string Password);

public record UserDto(int Id, string Email, string FullName, UserRole Role, string Tenant, int? CustomerId, string? CustomerNumber,
    KycStatus? KycStatus, string? MaskedPhone, bool PhoneVerified);
public record AuthResponse(string Token, DateTime ExpiresAt, UserDto User);

/// <summary>Sign-in result: a token, or (MFA) a one-time-code challenge to complete with POST /login/verify.</summary>
public record LoginResult(string? Token, DateTime? ExpiresAt, UserDto? User, MfaChallengeDto? Mfa);
public record TenantDto(string Code, string Name, bool MfaRequired);

/// <summary>Logins for every tenant. Users are scoped to the tenant of the portal they use (X-Oms-Tenant / token).</summary>
[ApiController]
[Route("api/auth")]
public class AuthController(AuthDbContext db, JwtOptions jwt, IEventPublisher events, ITenantContext tenant, OtpService otp) : ControllerBase
{
    private TenantInfo Tenant => Tenants.Find(tenant.Tenant)!;

    /// <summary>The tenant this request is for (from the portal URL).</summary>
    [HttpGet("tenant"), AllowAnonymous]
    public TenantDto CurrentTenant() => new(Tenant.Code, Tenant.Name, Tenant.MfaRequired);

    /// <summary>
    /// Customer self-registration (the onboarding app's first step). Raises CustomerRegistered and sends a code to the
    /// mobile number; POST /login/verify with that code completes the registration and returns the token.
    /// </summary>
    [HttpPost("register"), AllowAnonymous]
    public async Task<ActionResult<LoginResult>> Register(RegisterRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email) || await db.Customers.AnyAsync(c => c.Email == email))
            return Conflict(new ProblemDetails { Status = 409, Title = "An account with this email already exists." });

        // Ids are needed for the events, so save in steps inside one transaction (user + events, or nothing).
        var hash = PasswordHasher.Hash(req.Password);
        var challenge = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync();
            var customer = new Customer { FullName = req.FullName.Trim(), Email = email, Phone = req.Phone.Trim() };
            var user = new AppUser
            {
                Email = email, FullName = customer.FullName, Role = UserRole.Customer, Customer = customer,
                PasswordHash = hash, Phone = customer.Phone, LastLoginAt = DateTime.UtcNow,
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            events.Publish(new CustomerRegistered(customer.Id, customer.FullName, customer.Email, customer.Phone));
            var mfa = otp.Start(user, OtpPurpose.PhoneVerification);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return mfa;
        });
        return new LoginResult(null, null, null, challenge);
    }

    /// <summary>Password check. With MFA (tenant setting) the response is a code challenge, not a token.</summary>
    [HttpPost("login"), AllowAnonymous]
    public async Task<ActionResult<LoginResult>> Login(LoginRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await db.Users.Include(u => u.Customer).FirstOrDefaultAsync(u => u.Email == email);
        if (user is null || !PasswordHasher.Verify(req.Password, user.PasswordHash))
            return Unauthorized(new ProblemDetails { Status = 401, Title = "Invalid email or password." });

        if (!Tenant.MfaRequired) return Issue(user, user.Customer, mfa: false);
        if (string.IsNullOrEmpty(user.Phone))
            throw new BusinessRuleException("Sign-in needs a mobile number for the one-time code, and none is on file. Please contact support.");
        var purpose = user.PhoneVerified ? OtpPurpose.Login : OtpPurpose.PhoneVerification;
        var challenge = otp.Start(user, purpose);
        await db.SaveChangesAsync();
        return new LoginResult(null, null, null, challenge);
    }

    /// <summary>Completes sign-in (or registration) with the SMS code and returns the token.</summary>
    [HttpPost("login/verify"), AllowAnonymous]
    public async Task<ActionResult<LoginResult>> Verify(VerifyOtpRequest req)
    {
        var (user, purpose) = await otp.VerifyAsync(req.ChallengeId, req.Code);
        if (purpose == OtpPurpose.PhoneVerification && !user.PhoneVerified)
        {
            user.PhoneVerified = true;
            if (user.Customer is { } c)
            {
                c.Phone = user.Phone;
                events.Publish(new CustomerPhoneVerified(c.Id, c.FullName, user.Phone!));
            }
        }
        return Issue(user, user.Customer, mfa: true);
    }

    /// <summary>Sends a new code for the same challenge (60 s apart, at most 3 times).</summary>
    [HttpPost("login/resend"), AllowAnonymous]
    public async Task<ActionResult<MfaChallengeDto>> Resend(ResendOtpRequest req)
    {
        var challenge = await otp.ResendAsync(req.ChallengeId);
        await db.SaveChangesAsync();
        return challenge;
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
        var user = new AppUser
        {
            Email = email, FullName = req.FullName.Trim(), Role = UserRole.BackOffice, Phone = req.Phone.Trim(),
            PasswordHash = PasswordHasher.Hash(req.Password),   // the mobile number is verified by the first sign-in code
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return ToDto(user, null);
    }

    private static UserDto ToDto(AppUser u, Customer? c) =>
        new(u.Id, u.Email, u.FullName, u.Role, u.TenantId, u.CustomerId, c?.CustomerNumber, c?.KycStatus,
            u.Phone is null ? null : OtpService.MaskPhone(u.Phone), u.PhoneVerified);

    private LoginResult Issue(AppUser user, Customer? customer, bool mfa)
    {
        user.LastLoginAt = DateTime.UtcNow;
        db.SaveChanges();
        var expires = DateTime.UtcNow.AddMinutes(jwt.LifetimeMinutes);
        var claims = new Dictionary<string, object>
        {
            [OmsClaims.UserId] = user.Id.ToString(),
            [OmsClaims.Tenant] = user.TenantId,
            [OmsClaims.Email] = user.Email,
            [OmsClaims.Name] = user.FullName,
            [OmsClaims.Role] = user.Role.ToString(),
            ["amr"] = mfa ? "pwd otp" : "pwd",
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
        return new LoginResult(token, expires, ToDto(user, customer), null);
    }
}
