using Microsoft.Extensions.Primitives;
using TNO.Core.Extensions;
using TNO.Entities;

namespace TNO.Models.Filters;

/// <summary>
/// LiveEventFilter class, the query used to search live events.
/// </summary>
public class LiveEventFilter : PageFilter
{
    #region Properties
    /// <summary>
    /// get/set - Part of the event name, case-insensitive.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// get/set - Only events with one of these statuses.
    /// </summary>
    public LiveEventStatus[] Status { get; set; } = Array.Empty<LiveEventStatus>();

    /// <summary>
    /// get/set - Only events captured by this live source.
    /// </summary>
    public int? LiveSourceId { get; set; }
    #endregion

    #region Constructors
    /// <summary>
    /// Creates a new instance of a LiveEventFilter object.
    /// </summary>
    public LiveEventFilter() { }

    /// <summary>
    /// Creates a new instance of a LiveEventFilter object, initializes with the query parameters.
    /// </summary>
    /// <param name="queryParams"></param>
    public LiveEventFilter(Dictionary<string, StringValues> queryParams) : base(queryParams)
    {
        var filter = new Dictionary<string, StringValues>(queryParams, StringComparer.OrdinalIgnoreCase);

        this.Name = filter.GetStringValue(nameof(this.Name));
        this.Status = filter.GetEnumArrayValue<LiveEventStatus>(nameof(this.Status));
        this.LiveSourceId = filter.GetIntNullValue(nameof(this.LiveSourceId));
    }
    #endregion
}
