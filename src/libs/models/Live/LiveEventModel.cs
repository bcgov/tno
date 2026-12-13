using TNO.Entities;

namespace TNO.API.Models.Live;

/// <summary>
/// LiveEventModel class, one occurrence of a live audio broadcast.
/// </summary>
public class LiveEventModel : BaseTypeWithAuditColumnsModel<int>
{
    #region Properties
    public int LiveSourceId { get; set; }

    public string LiveSourceName { get; set; } = "";

    public string Language { get; set; } = "en-CA";

    public LiveEventStatus Status { get; set; }

    public DateTime? ScheduledStartOn { get; set; }

    public DateTime? ScheduledEndOn { get; set; }

    public DateTime? StartedOn { get; set; }

    public DateTime? EndedOn { get; set; }

    public string EndReason { get; set; } = "";

    public int? SourceId { get; set; }

    public string? SourceName { get; set; }

    public string? SourceCode { get; set; }

    public int? MediaTypeId { get; set; }

    public string? MediaTypeName { get; set; }

    public int? LicenseId { get; set; }

    public string? LicenseName { get; set; }

    public bool SaveAsContent { get; set; } = true;

    public long? ContentId { get; set; }

    public DateTime? ReplayUntil { get; set; }
    #endregion

    #region Constructors
    public LiveEventModel() { }

    public LiveEventModel(Entities.LiveEvent entity) : base(entity)
    {
        this.LiveSourceId = entity.LiveSourceId;
        this.LiveSourceName = entity.LiveSource?.Name ?? "";
        this.Language = entity.LiveSource?.Language ?? "en-CA";
        this.Status = entity.Status;
        this.ScheduledStartOn = entity.ScheduledStartOn;
        this.ScheduledEndOn = entity.ScheduledEndOn;
        this.StartedOn = entity.StartedOn;
        this.EndedOn = entity.EndedOn;
        this.EndReason = entity.EndReason;
        this.SourceId = entity.SourceId;
        this.SourceName = entity.Source?.Name;
        this.SourceCode = entity.Source?.Code;
        this.MediaTypeId = entity.MediaTypeId;
        this.MediaTypeName = entity.MediaType?.Name;
        this.LicenseId = entity.LicenseId;
        this.LicenseName = entity.License?.Name;
        this.SaveAsContent = entity.SaveAsContent;
        this.ContentId = entity.ContentId;
        this.ReplayUntil = entity.ReplayUntil;
    }
    #endregion

    #region Methods
    /// <summary>
    /// Copy the editable fields onto the entity. Status, times and content are controlled by Start/Stop.
    /// </summary>
    public Entities.LiveEvent CopyTo(Entities.LiveEvent entity)
    {
        entity.Name = this.Name;
        entity.Description = this.Description;
        entity.IsEnabled = this.IsEnabled;
        entity.SortOrder = this.SortOrder;
        entity.LiveSourceId = this.LiveSourceId;
        entity.ScheduledStartOn = this.ScheduledStartOn;
        entity.ScheduledEndOn = this.ScheduledEndOn;
        entity.SourceId = this.SourceId;
        entity.MediaTypeId = this.MediaTypeId;
        entity.LicenseId = this.LicenseId;
        entity.SaveAsContent = this.SaveAsContent;
        entity.Version = this.Version ?? 0;
        return entity;
    }
    #endregion
}
