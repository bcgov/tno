namespace TNO.DAL.Services;

/// <summary>
/// IssuedLinkGrant record, the result of issuing a link grant. It is the only place the token is
/// available: the database keeps its hash.
/// </summary>
/// <param name="Id">Primary key of the grant.</param>
/// <param name="Token">The token to place in the link.</param>
/// <param name="ExpiresOn">When the grant stops being valid (UTC).</param>
public sealed record IssuedLinkGrant(long Id, string Token, DateTime ExpiresOn);

/// <summary>
/// ILinkGrantService interface, issues and checks the grants that let an emailed link open one
/// report instance.
/// </summary>
public interface ILinkGrantService
{
    /// <summary>
    /// Issue a grant for the specified report instance. Grants of that instance that have expired
    /// are removed.
    /// </summary>
    /// <param name="instanceId">Primary key of the report instance.</param>
    /// <param name="lifetime">How long the grant is valid, from now. Must be more than zero.</param>
    /// <returns>The issued grant with its token, or null when the report instance does not exist.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The lifetime is zero or less.</exception>
    IssuedLinkGrant? Create(long instanceId, TimeSpan lifetime);

    /// <summary>
    /// Determine whether the specified token is a current grant for the specified report instance:
    /// it was issued for that instance, has not expired and has not been revoked.
    /// </summary>
    /// <param name="token">The token a link carried.</param>
    /// <param name="instanceId">Primary key of the report instance being opened.</param>
    /// <returns>True when the token grants access to the report instance.</returns>
    bool IsValid(string? token, long instanceId);

    /// <summary>
    /// Revoke the specified grant. A grant that is already revoked keeps its original revocation time.
    /// </summary>
    /// <param name="id">Primary key of the grant.</param>
    /// <returns>True when the grant exists.</returns>
    bool Revoke(long id);
}
