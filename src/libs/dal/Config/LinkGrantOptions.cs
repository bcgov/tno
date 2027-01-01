namespace TNO.DAL.Config;

/// <summary>
/// LinkGrantOptions class, configuration for the grants that emailed report links carry.
/// </summary>
public class LinkGrantOptions
{
    #region Properties
    /// <summary>
    /// get/set - The number of days a grant is valid for, counted from when it is issued.
    /// </summary>
    public int LifetimeDays { get; set; } = 7;
    #endregion
}
