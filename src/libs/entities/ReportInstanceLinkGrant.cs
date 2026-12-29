using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TNO.Entities;

/// <summary>
/// ReportInstanceLinkGrant class, provides a DB model for the permission an emailed link carries
/// to view one report instance. The link holds a random token; only the SHA-256 hash of the token
/// is stored, so the token cannot be read back from the database.
/// </summary>
[Table("report_instance_link_grant")]
public class ReportInstanceLinkGrant : AuditColumns
{
    #region Properties
    /// <summary>
    /// get/set - Primary key identity.
    /// </summary>
    [Key]
    [Column("id")]
    public long Id { get; set; }

    /// <summary>
    /// get/set - Foreign key to the report instance the grant gives access to.
    /// </summary>
    [Column("report_instance_id")]
    public long ReportInstanceId { get; set; }

    /// <summary>
    /// get/set - The report instance the grant gives access to.
    /// </summary>
    public virtual ReportInstance? ReportInstance { get; set; }

    /// <summary>
    /// get/set - The SHA-256 hash of the token, as lower-case hexadecimal.
    /// </summary>
    [Column("token_hash")]
    public string TokenHash { get; set; } = "";

    /// <summary>
    /// get/set - When the grant stops being valid. Set when the grant is issued and not changed afterwards.
    /// </summary>
    [Column("expires_on")]
    public DateTime ExpiresOn { get; set; }

    /// <summary>
    /// get/set - When the grant was revoked, or null when it has not been.
    /// </summary>
    [Column("revoked_on")]
    public DateTime? RevokedOn { get; set; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a ReportInstanceLinkGrant object.
    /// </summary>
    protected ReportInstanceLinkGrant() { }

    /// <summary>
    /// Creates a new instance of a ReportInstanceLinkGrant object, initializes with specified parameters.
    /// </summary>
    /// <param name="reportInstanceId"></param>
    /// <param name="tokenHash"></param>
    /// <param name="expiresOn"></param>
    public ReportInstanceLinkGrant(long reportInstanceId, string tokenHash, DateTime expiresOn)
    {
        this.ReportInstanceId = reportInstanceId;
        this.TokenHash = tokenHash;
        this.ExpiresOn = expiresOn;
    }
    #endregion
}
