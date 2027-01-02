using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TNO.DAL;
using TNO.DAL.Services;
using TNO.Entities;

namespace TNO.Test.DAL.Integration;

/// <summary>
/// Database integration tests for two requests that save the chart rows of the same report
/// instance and section at the same time. Row locks, the primary key and transactions decide the
/// outcome, so these run against PostgreSQL.
/// Run with 'TNO_TEST_POSTGRES' set (see PostgresFactAttribute).
/// </summary>
[Collection(PostgresCollection.Name)]
public class ReportInstanceChartIntegrationTest
{
    #region Variables
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private readonly PostgresFixture _fixture;
    #endregion

    #region Constructors
    public ReportInstanceChartIntegrationTest(PostgresFixture fixture)
    {
        _fixture = fixture;
    }
    #endregion

    #region Helpers
    /// <summary>
    /// A report with two sections and one instance, removed with everything that belongs to it.
    /// </summary>
    private sealed class Scenario : IDisposable
    {
        private readonly PostgresFixture _fixture;
        private readonly int _reportId;

        public long InstanceId { get; }
        public int SectionId { get; }
        public int OtherSectionId { get; }
        public int ChartTemplateId { get; }
        public int OtherChartTemplateId { get; }

        public Scenario(PostgresFixture fixture)
        {
            _fixture = fixture;
            using var context = fixture.CreateContext();
            var ownerId = context.Users.AsNoTracking().OrderBy(u => u.Id).Select(u => u.Id).First();
            var templateId = context.ReportTemplates.AsNoTracking().OrderBy(t => t.Id).Select(t => t.Id).First();
            var chartTemplateIds = context.ChartTemplates.AsNoTracking().OrderBy(t => t.Id).Select(t => t.Id).Take(2).ToArray();
            this.ChartTemplateId = chartTemplateIds[0];
            this.OtherChartTemplateId = chartTemplateIds[1];
            var report = new Report($"it-{Guid.NewGuid():N}", templateId, ownerId);
            context.Reports.Add(report);
            context.SaveChanges();
            _reportId = report.Id;
            var section = new ReportSection("charts", ReportSectionType.MediaAnalytics, report.Id);
            var otherSection = new ReportSection("other-charts", ReportSectionType.MediaAnalytics, report.Id);
            var instance = new ReportInstance(report.Id, ownerId);
            context.ReportSections.AddRange(section, otherSection);
            context.ReportInstances.Add(instance);
            context.SaveChanges();
            this.InstanceId = instance.Id;
            this.SectionId = section.Id;
            this.OtherSectionId = otherSection.Id;
        }

        /// <summary>
        /// A chart row, labelled with the request that computed it.
        /// </summary>
        public ReportInstanceChart Row(string by, int? chartTemplateId = null, int? sectionId = null) =>
            new(this.InstanceId, sectionId ?? this.SectionId, chartTemplateId ?? this.ChartTemplateId, "charts", JsonDocument.Parse($"{{\"by\":\"{by}\"}}")) { DocCount = 1, GeneratedOn = DateTime.UtcNow };

        public void Dispose()
        {
            using var context = _fixture.CreateContext();
            context.Reports.Where(r => r.Id == _reportId).ExecuteDelete();
        }
    }

    /// <summary>
    /// Holds a context's commit until another session is waiting for the rows it wrote, so the
    /// two requests overlap in the same way on every run.
    /// </summary>
    private sealed class CommitWhenAnotherSessionWaits(TNOContext monitor) : DbTransactionInterceptor
    {
        public ManualResetEventSlim Written { get; } = new();
        public bool AnotherSessionWaited { get; private set; }

        public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
        {
            this.Written.Set();
            var until = DateTime.UtcNow.Add(Limit);
            while (!this.AnotherSessionWaited && DateTime.UtcNow < until)
            {
                this.AnotherSessionWaited = monitor.Database
                    .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() AND wait_event_type = 'Lock' AND query LIKE '%report_instance_chart%'")
                    .Single() > 0;
                if (!this.AnotherSessionWaited) Thread.Sleep(20);
            }
            return result;
        }
    }

    private ReportInstanceService CreateService(TNOContext context)
        => new(context, _fixture.Principal, _fixture.Services, TestLogger.For<ReportInstanceService>());

    private static string? By(ReportInstanceChart row) => row.Data.RootElement.GetProperty("by").GetString();

    /// <summary>
    /// Save the section's charts as "first" and as "second" so that the second request reaches the
    /// database while the first has written its rows and not yet committed.
    /// </summary>
    private async Task<(TNOContext Context, ReportInstanceService Service, ReportInstanceChart[] Second)> SaveTwiceAtTheSameTimeAsync(Scenario scenario)
    {
        using var monitor = _fixture.CreateContext();
        var hold = new CommitWhenAnotherSessionWaits(monitor);
        var first = Task.Run(() =>
        {
            using var other = _fixture.CreateContext(hold);
            return CreateService(other).SaveCharts(scenario.InstanceId, [scenario.Row("first")], [scenario.SectionId]).ToArray();
        }, TestContext.Current.CancellationToken);
        while (!hold.Written.Wait(20, TestContext.Current.CancellationToken) && !first.IsCompleted) { }
        if (first.IsCompleted) await first;

        var context = _fixture.CreateContext();
        try
        {
            var service = CreateService(context);
            var second = service.SaveCharts(scenario.InstanceId, [scenario.Row("second")], [scenario.SectionId]).ToArray();

            Assert.Equal("first", By(Assert.Single(await first)));
            Assert.True(hold.AnotherSessionWaited, "The second request did not wait for the first, so the two did not overlap.");
            return (context, service, second);
        }
        catch
        {
            await Task.WhenAny(first);
            context.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The second request gets the rows the first stored, holds no pending chart changes, and the
    /// same request can go on to save another section.
    /// </summary>
    private void AssertTheStoredRowsWereKept(Scenario scenario, TNOContext context, ReportInstanceService service, ReportInstanceChart[] second)
    {
        Assert.Equal("first", By(Assert.Single(second)));
        Assert.Empty(context.ChangeTracker.Entries<ReportInstanceChart>());

        var next = service.SaveCharts(scenario.InstanceId, [scenario.Row("next", sectionId: scenario.OtherSectionId)], [scenario.OtherSectionId]).ToArray();
        Assert.Equal("next", By(Assert.Single(next)));

        using var reader = _fixture.CreateContext();
        var stored = CreateService(reader).FindCharts(scenario.InstanceId).ToDictionary(r => r.SectionId, By);
        Assert.Equal(2, stored.Count);
        Assert.Equal("first", stored[scenario.SectionId]);
        Assert.Equal("next", stored[scenario.OtherSectionId]);
    }
    #endregion

    #region Tests
    [PostgresFact]
    public async Task SaveCharts_WhileAnotherRequestStoresTheSameCharts_ReturnsTheStoredRows()
    {
        using var scenario = new Scenario(_fixture);

        var (context, service, second) = await SaveTwiceAtTheSameTimeAsync(scenario);

        using (context) AssertTheStoredRowsWereKept(scenario, context, service, second);
    }

    [PostgresFact]
    public async Task SaveCharts_WhileAnotherRequestReplacesTheStoredCharts_ReturnsTheStoredRows()
    {
        using var scenario = new Scenario(_fixture);
        // The section's stored row is for a chart that neither request saves again.
        using (var before = _fixture.CreateContext())
            CreateService(before).SaveCharts(scenario.InstanceId, [scenario.Row("before", scenario.OtherChartTemplateId)], [scenario.SectionId]);

        var (context, service, second) = await SaveTwiceAtTheSameTimeAsync(scenario);

        using (context) AssertTheStoredRowsWereKept(scenario, context, service, second);
    }

    [PostgresFact]
    public async Task SaveCharts_WhileAnotherRequestRemovesAStoredChart_ReturnsTheStoredRows()
    {
        using var scenario = new Scenario(_fixture);
        // The section has stored rows for two charts. Both requests save one of them, so each
        // updates that row and removes the other.
        using (var before = _fixture.CreateContext())
            CreateService(before).SaveCharts(scenario.InstanceId, [scenario.Row("before"), scenario.Row("before", scenario.OtherChartTemplateId)], [scenario.SectionId]);

        var (context, service, second) = await SaveTwiceAtTheSameTimeAsync(scenario);

        using (context) AssertTheStoredRowsWereKept(scenario, context, service, second);
    }

    [PostgresFact]
    public async Task SaveCharts_WhileAnotherRequestUpdatesTheSameCharts_StoresItsOwnRows()
    {
        using var scenario = new Scenario(_fixture);
        // The section's stored row is for the chart both requests save, so each updates it in place.
        using (var before = _fixture.CreateContext())
            CreateService(before).SaveCharts(scenario.InstanceId, [scenario.Row("before")], [scenario.SectionId]);

        var (context, _, second) = await SaveTwiceAtTheSameTimeAsync(scenario);

        using (context)
        {
            Assert.Equal("second", By(Assert.Single(second)));
            using var reader = _fixture.CreateContext();
            Assert.Equal("second", By(Assert.Single(CreateService(reader).FindCharts(scenario.InstanceId))));
        }
    }
    #endregion
}
