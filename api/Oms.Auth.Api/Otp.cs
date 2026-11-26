using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Auth;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

namespace Oms.Auth.Api;

public class MfaOptions
{
    /// <summary>
    /// TEST ENVIRONMENTS ONLY (simulated SMS gateway): return the code in the API response so testers can sign in.
    /// Must be false wherever real SMS are sent.
    /// </summary>
    public bool ExposeCodeInResponse { get; set; }
}

public record MfaChallengeDto(Guid ChallengeId, OtpPurpose Purpose, string MaskedPhone, DateTime ExpiresAt, int ResendAfterSeconds, string? TestCode);

/// <summary>
/// One-time codes for sign-in MFA and mobile verification. Codes are 6 random digits, stored only as an HMAC (keyed with
/// the JWT signing key) and delivered by the Notifications service (SendOtpSms through the outbox, so no SMS is lost).
/// </summary>
public class OtpService(AuthDbContext db, IEventPublisher events, JwtOptions jwt, Microsoft.Extensions.Options.IOptions<MfaOptions> options)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public const int MaxFailedAttempts = 5;
    public const int MaxResends = 3;

    /// <summary>Creates a challenge and queues its SMS. The caller saves.</summary>
    public MfaChallengeDto Start(AppUser user, OtpPurpose purpose)
    {
        var challenge = new OtpChallenge { UserId = user.Id, Purpose = purpose, ExpiresAt = DateTime.UtcNow + Lifetime };
        var code = NewCode();
        challenge.CodeHash = Hash(challenge.Id, code);
        db.OtpChallenges.Add(challenge);
        events.Publish(new SendOtpSms(challenge.Id, user.Id, user.Phone!, code, purpose.ToString(), challenge.ExpiresAt));
        return ToDto(challenge, user, code);
    }

    /// <summary>New code for the same challenge (rate-limited). The caller saves.</summary>
    public async Task<MfaChallengeDto> ResendAsync(Guid challengeId)
    {
        var (challenge, user) = await Open(challengeId);
        var wait = challenge.LastSentAt + ResendCooldown - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) throw new BusinessRuleException($"Please wait {Math.Ceiling(wait.TotalSeconds)} seconds before requesting a new code.");
        if (challenge.Resends >= MaxResends) throw new BusinessRuleException("Too many codes requested. Please sign in again.");
        var code = NewCode();
        challenge.CodeHash = Hash(challenge.Id, code);
        challenge.Resends++;
        challenge.LastSentAt = DateTime.UtcNow;
        challenge.ExpiresAt = DateTime.UtcNow + Lifetime;
        events.Publish(new SendOtpSms(challenge.Id, user.Id, user.Phone!, code, challenge.Purpose.ToString(), challenge.ExpiresAt));
        return ToDto(challenge, user, code);
    }

    /// <summary>Checks the code (constant time). Wrong codes count towards the limit. Returns the user and purpose on success.</summary>
    public async Task<(AppUser User, OtpPurpose Purpose)> VerifyAsync(Guid challengeId, string code)
    {
        var (challenge, user) = await Open(challengeId);
        var expected = Convert.FromBase64String(challenge.CodeHash);
        var actual = Convert.FromBase64String(Hash(challenge.Id, (code ?? "").Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            challenge.FailedAttempts++;
            await db.SaveChangesAsync();
            var left = MaxFailedAttempts - challenge.FailedAttempts;
            throw new BusinessRuleException(left > 0 ? $"Incorrect code. {left} attempt{(left == 1 ? "" : "s")} left." : "Too many incorrect codes. Please sign in again.");
        }
        challenge.ConsumedAt = DateTime.UtcNow;
        return (user, challenge.Purpose);
    }

    private async Task<(OtpChallenge, AppUser)> Open(Guid challengeId)
    {
        var challenge = await db.OtpChallenges.FirstOrDefaultAsync(c => c.Id == challengeId)
            ?? throw new BusinessRuleException("This code request was not found. Please sign in again.");
        if (challenge.ConsumedAt is not null) throw new BusinessRuleException("This code was already used. Please sign in again.");
        if (challenge.FailedAttempts >= MaxFailedAttempts) throw new BusinessRuleException("Too many incorrect codes. Please sign in again.");
        if (challenge.ExpiresAt < DateTime.UtcNow) throw new BusinessRuleException("The code has expired. Request a new one.");
        var user = await db.Users.Include(u => u.Customer).FirstAsync(u => u.Id == challenge.UserId);
        return (challenge, user);
    }

    private static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private string Hash(Guid challengeId, string code)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(jwt.SigningKey));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{challengeId:N}:{code}")));
    }

    private MfaChallengeDto ToDto(OtpChallenge c, AppUser user, string code) => new(
        c.Id, c.Purpose, MaskPhone(user.Phone!), c.ExpiresAt, (int)ResendCooldown.TotalSeconds,
        options.Value.ExposeCodeInResponse ? code : null);

    public static string MaskPhone(string phone) => phone.Length <= 4 ? "****" : phone[..4] + new string('•', Math.Max(0, phone.Length - 7)) + phone[^3..];
}
