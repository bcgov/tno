using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TNO.Entities;

namespace TNO.DAL.Services;

/// <summary>
/// LinkGrantService class, issues and checks the grants that let an emailed link open one report
/// instance. A token is 32 random bytes written as base64url. Only its SHA-256 hash is stored, so
/// a token is known to the caller that issued it and to nobody reading the database.
/// </summary>
public class LinkGrantService : ILinkGrantService
{
    #region Variables
    private const int TokenBytes = 32;

    /// <summary>
    /// The length of 32 bytes written as base64url without padding.
    /// </summary>
    private const int TokenLength = 43;
    private static readonly SearchValues<char> TokenCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");
    private readonly TNOContext _context;
    private readonly TimeProvider _timeProvider;
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LinkGrantService object, initializes with specified parameters.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="timeProvider">The clock; the system clock when none is registered.</param>
    public LinkGrantService(TNOContext context, TimeProvider? timeProvider = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Issue a grant for the specified report instance. Grants of that instance that have expired
    /// are removed.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="lifetime"></param>
    /// <returns>The issued grant with its token, or null when the report instance does not exist.</returns>
    /// <exception cref="ArgumentOutOfRangeException"></exception>
    public IssuedLinkGrant? Create(long instanceId, TimeSpan lifetime)
    {
        if (lifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lifetime), "The lifetime must be more than zero.");
        if (!_context.ReportInstances.Any(i => i.Id == instanceId)) return null;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        var grant = new ReportInstanceLinkGrant(instanceId, Hash(token), now.Add(lifetime));
        _context.ReportInstanceLinkGrants.Add(grant);
        _context.SaveChanges();

        RemoveExpired(instanceId, now);

        return new IssuedLinkGrant(grant.Id, token, grant.ExpiresOn);
    }

    /// <summary>
    /// Determine whether the specified token is a current grant for the specified report instance:
    /// it was issued for that instance, has not expired and has not been revoked.
    /// </summary>
    /// <param name="token"></param>
    /// <param name="instanceId"></param>
    /// <returns></returns>
    public bool IsValid(string? token, long instanceId)
    {
        // Only values with the shape of an issued token are looked up.
        if (token == null || token.Length != TokenLength || token.AsSpan().ContainsAnyExcept(TokenCharacters)) return false;

        var hash = Hash(token);
        var grant = _context.ReportInstanceLinkGrants.AsNoTracking().FirstOrDefault(g => g.TokenHash == hash);
        if (grant == null) return false;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(grant.TokenHash), Encoding.ASCII.GetBytes(hash))
            && grant.ReportInstanceId == instanceId
            && grant.RevokedOn == null
            && now < grant.ExpiresOn;
    }

    /// <summary>
    /// Revoke the specified grant. A grant that is already revoked keeps its original revocation time.
    /// </summary>
    /// <param name="id"></param>
    /// <returns>True when the grant exists.</returns>
    public bool Revoke(long id)
    {
        var grant = _context.ReportInstanceLinkGrants.FirstOrDefault(g => g.Id == id);
        if (grant == null) return false;
        if (grant.RevokedOn != null) return true;

        grant.RevokedOn = _timeProvider.GetUtcNow().UtcDateTime;
        _context.SaveChanges();
        return true;
    }

    /// <summary>
    /// Remove the grants of the specified report instance that have expired. Two requests for the
    /// same instance may select the same rows; the one that finds them already removed leaves the
    /// rest for a later request.
    /// </summary>
    /// <param name="instanceId"></param>
    /// <param name="now"></param>
    private void RemoveExpired(long instanceId, DateTime now)
    {
        var expired = _context.ReportInstanceLinkGrants.Where(g => g.ReportInstanceId == instanceId && g.ExpiresOn <= now).ToArray();
        if (expired.Length == 0) return;

        _context.ReportInstanceLinkGrants.RemoveRange(expired);
        try
        {
            _context.SaveChanges();
        }
        catch (DbUpdateConcurrencyException)
        {
            foreach (var grant in expired)
                _context.Entry(grant).State = EntityState.Detached;
        }
    }

    /// <summary>
    /// The SHA-256 hash of the specified token, as lower-case hexadecimal.
    /// </summary>
    /// <param name="token"></param>
    /// <returns></returns>
    private static string Hash(string token)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
    }
    #endregion
}
