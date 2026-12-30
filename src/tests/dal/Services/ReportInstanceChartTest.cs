using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using TNO.DAL;
using TNO.DAL.Services;
using TNO.Entities;
using TNO.Test.Core;

namespace TNO.Test.DAL;

/// <summary>
/// The chart data stored with an instance is what later renders read, so replacing part of it must
/// not disturb the rest.
/// </summary>
public class ReportInstanceChartTest : IDisposable
{
    readonly TestHelper helper = new();

    public ReportInstanceChartTest()
    {
        helper.Build((services) =>
        {
            services.AddTNOContext("report-instance-chart");
            services.AddPrincipalForRole("editor");
            services.AddOptions();
            services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
            services.AddSingleton<IReportInstanceService, ReportInstanceService>();
        });
    }

    private static ReportInstanceChart Row(int sectionId, int chartId, string json) =>
        new(1, sectionId, chartId, $"section-{sectionId}", JsonDocument.Parse(json)) { DocCount = 5, GeneratedOn = DateTime.UtcNow };

    [Fact]
    public void SaveCharts_WithSections_OnlyReplacesThoseSections()
    {
        var service = helper.Provider.GetRequiredService<IReportInstanceService>();
        service.SaveCharts(1, [Row(1, 1, "{\"a\":1}"), Row(2, 1, "{\"b\":1}")]);
        helper.Provider.GetRequiredService<TNOContext>().ChangeTracker.Clear();

        service.SaveCharts(1, [Row(1, 2, "{\"a\":2}")], [1]);
        helper.Provider.GetRequiredService<TNOContext>().ChangeTracker.Clear();

        var rows = service.FindCharts(1).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, r => r.SectionId == 1 && r.ChartTemplateId == 2);
        Assert.Contains(rows, r => r.SectionId == 2 && r.ChartTemplateId == 1);
    }

    [Fact]
    public void SaveCharts_WithoutSections_ReplacesEveryRow()
    {
        var service = helper.Provider.GetRequiredService<IReportInstanceService>();
        service.SaveCharts(1, [Row(1, 1, "{}"), Row(2, 1, "{}")]);
        helper.Provider.GetRequiredService<TNOContext>().ChangeTracker.Clear();

        service.SaveCharts(1, [Row(1, 1, "{}")]);
        helper.Provider.GetRequiredService<TNOContext>().ChangeTracker.Clear();

        Assert.Single(service.FindCharts(1));
    }

    #region Two requests saving the same charts
    /// <summary>
    /// Runs an action in place of a context's first save, standing in for what the database does
    /// when another request reaches the same rows first.
    /// </summary>
    private sealed class OnFirstSave(System.Action action) : SaveChangesInterceptor
    {
        private bool _ran;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            if (_ran) return result;
            _ran = true;
            action();
            return result;
        }
    }

    private sealed class Log : ILogger<ReportInstanceService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }

    /// <summary>
    /// One database that the request under test and the other request each open a context on.
    /// </summary>
    private sealed class Database
    {
        private readonly InMemoryDatabaseRoot _root = new();
        private readonly string _name = "report-instance-chart-" + Guid.NewGuid();
        private readonly IServiceProvider _services = new ServiceCollection().BuildServiceProvider();

        public Log Log { get; } = new();

        public TNOContext Open(params IInterceptor[] interceptors) => new TnoTestContext(new DbContextOptionsBuilder<TNOContext>()
            .UseInMemoryDatabase(_name, _root)
            .ConfigureWarnings(o => o.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(interceptors)
            .Options);

        public ReportInstanceService Service(TNOContext context) => new(context, new ClaimsPrincipal(), _services, this.Log);

        /// <summary>
        /// Save chart rows as a request of its own.
        /// </summary>
        public void Save(IEnumerable<ReportInstanceChart> rows, int[]? sectionIds = null)
        {
            using var context = Open();
            new ReportInstanceService(context, new ClaimsPrincipal(), _services, Microsoft.Extensions.Logging.Abstractions.NullLogger<ReportInstanceService>.Instance).SaveCharts(1, rows, sectionIds);
        }

        public (int SectionId, int ChartTemplateId, string? By)[] Stored()
        {
            using var context = Open();
            return [.. Service(context).FindCharts(1).Select(Key)];
        }
    }

    private static ReportInstanceChart RowBy(int sectionId, int chartId, string by) => Row(sectionId, chartId, $"{{\"by\":\"{by}\"}}");

    private static (int SectionId, int ChartTemplateId, string? By) Key(ReportInstanceChart row) =>
        (row.SectionId, row.ChartTemplateId, row.Data.RootElement.GetProperty("by").GetString());

    private static DbUpdateException KeyExists(string constraint) =>
        new("An error occurred while saving the entity changes.", new PostgresException("duplicate key value violates unique constraint", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: constraint));

    [Fact]
    public void SaveCharts_WhenAnotherRequestStoredTheSameRowsFirst_ReturnsTheStoredRows()
    {
        var database = new Database();
        database.Save([RowBy(2, 1, "before")]);
        using var context = database.Open(new OnFirstSave(() =>
        {
            database.Save([RowBy(1, 1, "other")], [1]);
            throw KeyExists("PK_report_instance_chart");
        }));
        var service = database.Service(context);

        var result = service.SaveCharts(1, [RowBy(1, 1, "this")], [1]).ToArray();

        // The rows of the section that was saved, as the other request stored them.
        Assert.Equal([(1, 1, "other")], result.Select(Key));
        Assert.Empty(context.ChangeTracker.Entries<ReportInstanceChart>());
        var entry = Assert.Single(database.Log.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("Another request stored these charts first. Report instance: 1, sections: 1", entry.Message);

        // The same request goes on to its next section.
        var next = service.SaveCharts(1, [RowBy(2, 1, "next")], [2]).ToArray();
        Assert.Equal([(2, 1, "next")], next.Select(Key));
        Assert.Equal([(1, 1, "other"), (2, 1, "next")], database.Stored());
        Assert.Single(database.Log.Entries);
    }

    [Fact]
    public void SaveCharts_WhenAnotherRequestRemovedTheSameRowsFirst_ReturnsTheStoredRows()
    {
        var database = new Database();
        database.Save([RowBy(1, 1, "before"), RowBy(1, 2, "before"), RowBy(2, 1, "before")]);
        // Both requests leave the section without charts. This request's rows to remove are gone
        // when it saves.
        using var context = database.Open(new OnFirstSave(() => database.Save([], [1])));
        var service = database.Service(context);

        var result = service.SaveCharts(1, [], [1]).ToArray();

        Assert.Empty(result);
        Assert.Empty(context.ChangeTracker.Entries<ReportInstanceChart>());
        Assert.Equal(LogLevel.Information, Assert.Single(database.Log.Entries).Level);

        var next = service.SaveCharts(1, [RowBy(2, 1, "next")], [2]).ToArray();
        Assert.Equal([(2, 1, "next")], next.Select(Key));
        Assert.Equal([(2, 1, "next")], database.Stored());
    }

    [Fact]
    public void SaveCharts_WithoutSections_WhenAnotherRequestStoredTheRowsFirst_ReturnsEveryStoredRowInTheOrderGiven()
    {
        var database = new Database();
        using var context = database.Open(new OnFirstSave(() =>
        {
            database.Save([RowBy(1, 1, "other"), RowBy(1, 2, "other"), RowBy(2, 1, "other"), RowBy(3, 1, "other")]);
            throw KeyExists("PK_report_instance_chart");
        }));

        var result = database.Service(context).SaveCharts(1, [RowBy(2, 1, "this"), RowBy(1, 2, "this"), RowBy(1, 1, "this")]).ToArray();

        // The rows in the order they were given, then any other stored row.
        Assert.Equal([(2, 1, "other"), (1, 2, "other"), (1, 1, "other"), (3, 1, "other")], result.Select(Key));
        Assert.Equal("Another request stored these charts first. Report instance: 1, sections: all", Assert.Single(database.Log.Entries).Message);
    }

    [Fact]
    public void SaveCharts_WhenAnotherKeyExists_Throws()
    {
        var database = new Database();
        var error = KeyExists("IX_another_constraint");
        using var context = database.Open(new OnFirstSave(() => throw error));

        var thrown = Assert.Throws<DbUpdateException>(() => database.Service(context).SaveCharts(1, [RowBy(1, 1, "this")], [1]));

        Assert.Same(error, thrown);
        Assert.Empty(database.Log.Entries);
    }

    [Fact]
    public void SaveCharts_WhenTheSaveFailsForAnotherReason_Throws()
    {
        var database = new Database();
        var error = new DbUpdateException("An error occurred while saving the entity changes.");
        using var context = database.Open(new OnFirstSave(() => throw error));

        var thrown = Assert.Throws<DbUpdateException>(() => database.Service(context).SaveCharts(1, [RowBy(1, 1, "this")], [1]));

        Assert.Same(error, thrown);
        Assert.Empty(database.Log.Entries);
    }

    [Fact]
    public void SaveCharts_WhenAnotherEntityWasChangedFirst_Throws()
    {
        var database = new Database();
        using (var setup = database.Open())
        {
            setup.ReportInstances.Add(new ReportInstance(1, 12, 1));
            setup.SaveChanges();
        }
        using var context = database.Open(new OnFirstSave(() =>
        {
            using var other = database.Open();
            other.ReportInstances.Remove(other.ReportInstances.Single(i => i.Id == 1));
            other.SaveChanges();
        }));
        // The request holds a change to another entity, saved with the charts.
        context.ReportInstances.Single(i => i.Id == 1).Subject = "changed";

        var thrown = Assert.Throws<DbUpdateConcurrencyException>(() => database.Service(context).SaveCharts(1, [], [1]));

        Assert.IsType<ReportInstance>(Assert.Single(thrown.Entries).Entity);
        Assert.Empty(database.Log.Entries);
    }
    #endregion

    public void Dispose() => GC.SuppressFinalize(this);
}
