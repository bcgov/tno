namespace TNO.API.Models.Live;

/// <summary>
/// LiveKeywordGroupModel class, a user's keywords matched against live transcripts.
/// </summary>
public class LiveKeywordGroupModel : BaseTypeWithAuditColumnsModel<int>
{
    #region Properties
    public int OwnerId { get; set; }

    public string OwnerName { get; set; } = "";

    /// <summary>
    /// get/set - The owner's email.
    /// </summary>
    public string OwnerEmail { get; set; } = "";

    public string[] Keywords { get; set; } = Array.Empty<string>();

    /// <summary>
    /// get/set - The color the group's keywords are highlighted with in transcripts, as '#rrggbb'.
    /// </summary>
    public string Color { get; set; } = Entities.LiveKeywordGroup.DefaultColor;

    public int NotificationId { get; set; }

    public IEnumerable<LiveKeywordSubscriberModel> Subscribers { get; set; } = Array.Empty<LiveKeywordSubscriberModel>();
    #endregion

    #region Constructors
    public LiveKeywordGroupModel() { }

    public LiveKeywordGroupModel(Entities.LiveKeywordGroup entity) : base(entity)
    {
        this.OwnerId = entity.OwnerId;
        this.OwnerName = String.IsNullOrWhiteSpace(entity.Owner?.DisplayName) ? entity.Owner?.Username ?? "" : entity.Owner.DisplayName;
        this.OwnerEmail = entity.Owner?.Email ?? "";
        this.Keywords = entity.Keywords;
        this.Color = entity.Color;
        this.NotificationId = entity.NotificationId;
        this.Subscribers = entity.Notification?.SubscribersManyToMany.Select(s => new LiveKeywordSubscriberModel(s)).OrderBy(s => s.DisplayName).ToArray()
            ?? Array.Empty<LiveKeywordSubscriberModel>();
    }
    #endregion
}
