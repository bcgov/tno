using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TNO.Entities;

namespace TNO.DAL.Services;

/// <summary>
/// LiveSourceService class, provides a service to manage live audio capture sources.
/// </summary>
public class LiveSourceService : BaseService<LiveSource, int>, ILiveSourceService
{
    #region Constructors
    public LiveSourceService(TNOContext dbContext, ClaimsPrincipal principal, IServiceProvider serviceProvider, ILogger<LiveSourceService> logger) : base(dbContext, principal, serviceProvider, logger)
    {
    }
    #endregion

    #region Methods
    public IEnumerable<LiveSource> FindAll()
    {
        return this.Context.LiveSources
            .AsNoTracking()
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .ToArray();
    }

    public LiveSource? FindByIngestKeyHash(string ingestKeyHash)
    {
        return this.Context.LiveSources
            .AsNoTracking()
            .FirstOrDefault(s => s.IngestKeyHash == ingestKeyHash && s.IsEnabled);
    }

    public async Task UpdateLastAudioOnAsync(int id, DateTime lastAudioOn)
    {
        await this.Context.LiveSources
            .Where(s => s.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastAudioOn, lastAudioOn));
    }
    #endregion
}
