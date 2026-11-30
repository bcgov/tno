using TNO.DAL.Services;

namespace TNO.API.Filters;

/// <summary>
/// ETagLookupFilterAttribute class, provides an ETag for the lookups endpoints.
/// The lookups include the settings, which do not update the 'lookups' cache table row,
/// so the ETag also includes the version stamp of the settings.
/// </summary>
public class ETagLookupFilterAttribute : ETagCacheTableFilterAttribute
{
    #region Constructors
    /// <summary>
    /// Creates a new instance of an ETagLookupFilterAttribute object, initializes with specified parameter.
    /// </summary>
    /// <param name="key">The cache key.</param>
    public ETagLookupFilterAttribute(string key = "lookups") : base(key)
    {
    }
    #endregion

    #region Methods
    /// <summary>
    /// Combine the cache table value with the settings version stamp.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="cacheValue"></param>
    /// <returns></returns>
    protected override string GenerateETag(HttpContext context, string cacheValue)
    {
        var settingService = context.RequestServices.GetService<ISettingService>();
        return settingService == null ? cacheValue : $"{cacheValue}-{settingService.GetVersionStamp()}";
    }
    #endregion
}
