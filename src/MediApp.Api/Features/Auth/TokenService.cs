using MediApp.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NodaTime;

namespace MediApp.Api.Features.Auth;

public sealed class TokenService(AppDbContext db, IOptions<JwtOptions> options, IClock clock)
{
    private static readonly Duration RetryWindow = Duration.FromMinutes(1);

    private readonly JwtOptions _options = options.Value;

    public async Task<AuthResponse> StartSessionAsync(AppUser user, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant();
        var (refreshToken, refreshValue) = AddRefreshToken(user.Id, familyId: Guid.CreateVersion7(), now);
        await db.SaveChangesAsync(ct);
        return CreateResponse(user.Id, now, refreshToken, refreshValue);
    }

    public async Task<AuthResponse?> RefreshAsync(string presentedToken, CancellationToken ct)
    {
        var hash = RefreshToken.Hash(presentedToken);
        var current = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (current is null)
        {
            return null;
        }

        var now = clock.GetCurrentInstant();
        if (current.RevokedAt is { } revokedAt)
        {
            // A retry whose answer got lost: the unused replacement is replaced instead.
            var replacement = now - revokedAt < RetryWindow
                ? await db.RefreshTokens.SingleOrDefaultAsync(
                    t => t.FamilyId == current.FamilyId && t.RevokedAt == null && t.CreatedAt == revokedAt, ct)
                : null;
            if (replacement is null)
            {
                // A replaced token came back, maybe a stolen copy. End the whole session.
                await RevokeFamilyAsync(current.FamilyId, now, ct);
                return null;
            }

            current = replacement;
        }

        if (current.ExpiresAt <= now)
        {
            return null;
        }

        current.RevokedAt = now;
        var (next, nextValue) = AddRefreshToken(current.UserId, current.FamilyId, now);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request replaced this token at the same moment.
            return null;
        }

        return CreateResponse(current.UserId, now, next, nextValue);
    }

    public async Task EndSessionAsync(string presentedToken, CancellationToken ct)
    {
        var hash = RefreshToken.Hash(presentedToken);
        var familyId = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => (Guid?)t.FamilyId)
            .SingleOrDefaultAsync(ct);

        if (familyId is not null)
        {
            await RevokeFamilyAsync(familyId.Value, clock.GetCurrentInstant(), ct);
        }
    }

    private (RefreshToken Token, string Value) AddRefreshToken(Guid userId, Guid familyId, Instant now)
    {
        var (token, value) = RefreshToken.Create(userId, familyId, now, Duration.FromDays(_options.RefreshTokenDays));
        db.RefreshTokens.Add(token);
        return (token, value);
    }

    private Task RevokeFamilyAsync(Guid familyId, Instant now, CancellationToken ct) =>
        db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, now), ct);

    private AuthResponse CreateResponse(Guid userId, Instant now, RefreshToken refreshToken, string refreshValue)
    {
        var accessExpiresAt = now + Duration.FromMinutes(_options.AccessTokenMinutes);

        // Only the account id, no email or health data.
        var accessToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.ToDateTimeUtc(),
            NotBefore = now.ToDateTimeUtc(),
            Expires = accessExpiresAt.ToDateTimeUtc(),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = userId.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
            },
            SigningCredentials = new SigningCredentials(_options.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
        });

        return new AuthResponse(
            accessToken,
            accessExpiresAt.ToDateTimeOffset(),
            refreshValue,
            refreshToken.ExpiresAt.ToDateTimeOffset());
    }
}
