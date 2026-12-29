using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using TNO.DAL;
using TNO.DAL.Config;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Test.Core;

namespace TNO.Test.DAL;

/// <summary>
/// A link grant lets an emailed link open one report instance until the grant expires or is
/// revoked. The token is returned once when the grant is issued and only its hash is stored.
/// </summary>
public class LinkGrantServiceTest
{
    private const long InstanceId = 31;
    private const long OtherInstanceId = 32;
    private static readonly DateTimeOffset Start = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start;
        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    /// <summary>
    /// Runs an action just before a save that removes grants, standing in for another request
    /// that reaches the same rows first.
    /// </summary>
    private sealed class BeforeGrantsAreRemoved(System.Action action) : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            if (eventData.Context!.ChangeTracker.Entries<ReportInstanceLinkGrant>().Any(e => e.State == EntityState.Deleted)) action();
            return result;
        }
    }

    private readonly TNOContext _context = DbContextHelper.Build("link-grant-" + Guid.NewGuid());
    private readonly Clock _clock = new();
    private readonly LinkGrantService _service;

    public LinkGrantServiceTest()
    {
        _context.ReportInstances.AddRange(new ReportInstance(InstanceId, 12, 1), new ReportInstance(OtherInstanceId, 13, 1));
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        _service = new LinkGrantService(_context, _clock);
    }

    private IssuedLinkGrant Issue(long instanceId = InstanceId, TimeSpan? lifetime = null)
    {
        var issued = _service.Create(instanceId, lifetime ?? Lifetime);
        Assert.NotNull(issued);
        _context.ChangeTracker.Clear();
        return issued;
    }

    [Fact]
    public void Create_ReturnsATokenThatIsValidForItsInstanceOnly()
    {
        var issued = Issue();

        Assert.True(_service.IsValid(issued.Token, InstanceId));
        Assert.False(_service.IsValid(issued.Token, OtherInstanceId));
        Assert.False(_service.IsValid(issued.Token, 999));
    }

    [Fact]
    public void Create_ReturnsADifferentTokenForEachGrant()
    {
        var first = Issue();
        var second = Issue();

        Assert.NotEqual(first.Token, second.Token);
        Assert.NotEqual(first.Id, second.Id);
        Assert.True(_service.IsValid(first.Token, InstanceId));
        Assert.True(_service.IsValid(second.Token, InstanceId));
        Assert.Equal(2, _context.ReportInstanceLinkGrants.Count(g => g.ReportInstanceId == InstanceId));
    }

    [Fact]
    public void Create_TokenIs32BytesAsBase64Url()
    {
        var issued = Issue();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", issued.Token);
    }

    [Fact]
    public void Create_StoresTheHashAndNoColumnHoldsTheToken()
    {
        var issued = Issue();

        var row = Assert.Single(_context.ReportInstanceLinkGrants);
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(issued.Token)));
        Assert.Equal(expectedHash, row.TokenHash);
        Assert.Matches("^[0-9a-f]{64}$", row.TokenHash);
        Assert.Equal(issued.Id, row.Id);
        Assert.Equal(InstanceId, row.ReportInstanceId);
        Assert.Null(row.RevokedOn);

        var stored = _context.Entry(row).Properties.Select(p => Convert.ToString(p.CurrentValue) ?? "").ToArray();
        Assert.NotEmpty(stored);
        Assert.DoesNotContain(stored, value => value.Contains(issued.Token, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Create_SetsTheExpiryFromTheLifetime()
    {
        var issued = Issue(lifetime: TimeSpan.FromDays(3));

        var expected = Start.UtcDateTime.AddDays(3);
        Assert.Equal(expected, issued.ExpiresOn);
        Assert.Equal(DateTimeKind.Utc, issued.ExpiresOn.Kind);
        Assert.Equal(expected, Assert.Single(_context.ReportInstanceLinkGrants).ExpiresOn);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithALifetimeOfZeroOrLess_IsRefused(int days)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _service.Create(InstanceId, TimeSpan.FromDays(days)));
        Assert.Empty(_context.ReportInstanceLinkGrants);
    }

    [Fact]
    public void Create_ForAnInstanceThatDoesNotExist_ReturnsNothingAndStoresNothing()
    {
        Assert.Null(_service.Create(999, Lifetime));
        Assert.Empty(_context.ReportInstanceLinkGrants);
    }

    [Fact]
    public void Create_RemovesTheExpiredGrantsOfThatInstanceOnly()
    {
        var expired = Issue(lifetime: TimeSpan.FromDays(1));
        var current = Issue(lifetime: TimeSpan.FromDays(10));
        var otherExpired = Issue(OtherInstanceId, TimeSpan.FromDays(1));

        _clock.Now = Start.AddDays(2);
        var issued = Issue();

        var ids = _context.ReportInstanceLinkGrants.Select(g => g.Id).ToArray();
        Assert.DoesNotContain(expired.Id, ids);
        Assert.Contains(current.Id, ids);
        Assert.Contains(otherExpired.Id, ids);
        Assert.Contains(issued.Id, ids);
        Assert.True(_service.IsValid(current.Token, InstanceId));
        Assert.True(_service.IsValid(issued.Token, InstanceId));
    }

    [Fact]
    public void Create_WhenAnotherRequestRemovedTheExpiredGrantsFirst_StillIssuesTheGrant()
    {
        var root = new InMemoryDatabaseRoot();
        var name = "link-grant-shared-" + Guid.NewGuid();
        TNOContext Open(params IInterceptor[] interceptors) => new TnoTestContext(new DbContextOptionsBuilder<TNOContext>()
            .UseInMemoryDatabase(name, root)
            .ConfigureWarnings(o => o.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(interceptors)
            .Options);

        using var other = Open();
        other.ReportInstances.Add(new ReportInstance(InstanceId, 12, 1));
        other.SaveChanges();
        Assert.NotNull(new LinkGrantService(other, _clock).Create(InstanceId, TimeSpan.FromDays(1)));
        other.ChangeTracker.Clear();

        _clock.Now = Start.AddDays(2);
        var removals = 0;
        using var context = Open(new BeforeGrantsAreRemoved(() =>
        {
            removals++;
            other.ReportInstanceLinkGrants.RemoveRange(other.ReportInstanceLinkGrants.Where(g => g.ExpiresOn <= _clock.Now.UtcDateTime));
            other.SaveChanges();
            other.ChangeTracker.Clear();
        }));
        var service = new LinkGrantService(context, _clock);

        var issued = service.Create(InstanceId, Lifetime);

        Assert.NotNull(issued);
        Assert.Equal(1, removals);
        Assert.DoesNotContain(context.ChangeTracker.Entries<ReportInstanceLinkGrant>(), e => e.State == EntityState.Deleted);
        Assert.Equal(0, context.SaveChanges());
        Assert.True(service.IsValid(issued.Token, InstanceId));
        Assert.Equal(issued.Id, Assert.Single(other.ReportInstanceLinkGrants.AsNoTracking()).Id);
    }

    [Fact]
    public void IsValid_UntilTheExpiryTimeAndNotFromIt()
    {
        var issued = Issue();

        _clock.Now = Start.Add(Lifetime).AddSeconds(-1);
        Assert.True(_service.IsValid(issued.Token, InstanceId));

        _clock.Now = Start.Add(Lifetime);
        Assert.False(_service.IsValid(issued.Token, InstanceId));

        _clock.Now = Start.Add(Lifetime).AddDays(1);
        Assert.False(_service.IsValid(issued.Token, InstanceId));
    }

    [Fact]
    public void IsValid_AfterTheGrantIsRevoked_IsFalse()
    {
        var revoked = Issue();
        var kept = Issue();

        Assert.True(_service.Revoke(revoked.Id));
        _context.ChangeTracker.Clear();

        Assert.False(_service.IsValid(revoked.Token, InstanceId));
        Assert.True(_service.IsValid(kept.Token, InstanceId));
        Assert.Equal(Start.UtcDateTime, _context.ReportInstanceLinkGrants.Single(g => g.Id == revoked.Id).RevokedOn);
    }

    [Fact]
    public void Revoke_AGrantThatIsAlreadyRevoked_KeepsTheFirstRevocationTime()
    {
        var issued = Issue();
        Assert.True(_service.Revoke(issued.Id));
        _context.ChangeTracker.Clear();

        _clock.Now = Start.AddHours(5);
        Assert.True(_service.Revoke(issued.Id));
        _context.ChangeTracker.Clear();

        Assert.Equal(Start.UtcDateTime, _context.ReportInstanceLinkGrants.Single(g => g.Id == issued.Id).RevokedOn);
    }

    [Fact]
    public void Revoke_AGrantThatDoesNotExist_ReturnsFalse()
    {
        Assert.False(_service.Revoke(999));
    }

    [Fact]
    public void IsValid_AfterTheInstanceIsDeleted_IsFalse()
    {
        var issued = Issue();
        var other = Issue(OtherInstanceId);

        // The database removes grants with their instance. The in-memory provider applies the
        // same rule to the rows the context has loaded.
        _context.ReportInstanceLinkGrants.Load();
        _context.ReportInstances.Remove(_context.ReportInstances.Single(i => i.Id == InstanceId));
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        Assert.False(_service.IsValid(issued.Token, InstanceId));
        Assert.Empty(_context.ReportInstanceLinkGrants.Where(g => g.ReportInstanceId == InstanceId));
        Assert.True(_service.IsValid(other.Token, OtherInstanceId));
    }

    [Fact]
    public void Model_GrantsAreRemovedWithTheirInstanceAndAHashIsUnique()
    {
        var entity = _context.Model.FindEntityType(typeof(ReportInstanceLinkGrant));
        Assert.NotNull(entity);

        var foreignKey = Assert.Single(entity.GetForeignKeys());
        Assert.Equal(typeof(ReportInstance), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
        Assert.True(foreignKey.IsRequired);

        var hashIndex = Assert.Single(entity.GetIndexes(), i => i.Properties.Single().Name == nameof(ReportInstanceLinkGrant.TokenHash));
        Assert.True(hashIndex.IsUnique);
        Assert.Equal(64, entity.FindProperty(nameof(ReportInstanceLinkGrant.TokenHash))!.GetMaxLength());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA A")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+A")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=A")]
    public void IsValid_ForAValueThatIsNotAnIssuedToken_IsFalse(string? value)
    {
        Issue();

        Assert.False(_service.IsValid(value, InstanceId));
    }

    [Fact]
    public void IsValid_ForATokenThatWasNeverIssued_IsFalse()
    {
        Issue();
        var neverIssued = System.Buffers.Text.Base64Url.EncodeToString(new byte[32]);

        Assert.False(_service.IsValid(neverIssued, InstanceId));
    }

    [Fact]
    public void IsValid_ForTheStoredHash_IsFalse()
    {
        Issue();
        var hash = _context.ReportInstanceLinkGrants.Single().TokenHash;

        Assert.False(_service.IsValid(hash, InstanceId));
    }

    [Fact]
    public void Service_ResolvesWithTheSystemClockWhenNoClockIsRegistered()
    {
        using var helper = new TestHelper();
        helper.Build(services =>
        {
            services.AddTNOContext("link-grant-services-" + Guid.NewGuid());
            services.AddScoped<ILinkGrantService, LinkGrantService>();
        });
        var context = helper.Provider.GetRequiredService<TNOContext>();
        context.ReportInstances.Add(new ReportInstance(InstanceId, 12, 1));
        context.SaveChanges();

        var service = helper.Provider.GetRequiredService<ILinkGrantService>();
        var before = DateTime.UtcNow;
        var issued = service.Create(InstanceId, Lifetime);

        Assert.NotNull(issued);
        Assert.InRange(issued.ExpiresOn, before.Add(Lifetime), DateTime.UtcNow.Add(Lifetime));
        Assert.True(service.IsValid(issued.Token, InstanceId));
    }

    [Fact]
    public void Options_DefaultLifetimeIsSevenDays()
    {
        Assert.Equal(7, new LinkGrantOptions().LifetimeDays);
    }
}
