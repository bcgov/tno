using System.ComponentModel.DataAnnotations.Schema;

namespace TNO.Entities;

/// <summary>
/// LiveKeywordGroup class, provides a DB model for a user's set of keywords matched against live transcripts.
/// Each group owns one notification; that notification's subscribers receive the group's alerts.
/// </summary>
[Table("live_keyword_group")]
public class LiveKeywordGroup : BaseType<int>
{
    #region Properties
    [Column("owner_id")]
    public int OwnerId { get; set; }

    public virtual User? Owner { get; set; }

    /// <summary>
    /// get/set - The words and phrases; any one of them matching triggers the group.
    /// </summary>
    [Column("keywords")]
    public string[] Keywords { get; set; } = Array.Empty<string>();

    /// <summary>
    /// get/set - The color the group's keywords are highlighted with in transcripts, as '#rrggbb'.
    /// </summary>
    [Column("color")]
    public string Color { get; set; } = DefaultColor;

    /// <summary>
    /// The color a group is given when none is chosen.
    /// </summary>
    public const string DefaultColor = "#fcba19";

    /// <summary>
    /// get/set - The notification that delivers this group's alerts.
    /// </summary>
    [Column("notification_id")]
    public int NotificationId { get; set; }

    public virtual Notification? Notification { get; set; }

    public virtual List<LiveKeywordAlert> Alerts { get; } = new List<LiveKeywordAlert>();
    #endregion

    #region Constructors
    protected LiveKeywordGroup() : base() { }

    public LiveKeywordGroup(string name, int ownerId, int notificationId) : base(0, name)
    {
        this.OwnerId = ownerId;
        this.NotificationId = notificationId;
    }
    #endregion
}
