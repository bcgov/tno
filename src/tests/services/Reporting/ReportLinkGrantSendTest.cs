using System.Security.Claims;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Moq;
using TNO.API.Areas.Services.Models.Report;
using ReportInstanceModel = TNO.API.Areas.Services.Models.ReportInstance.ReportInstanceModel;
using TNO.Ches;
using TNO.Ches.Configuration;
using TNO.Ches.Models;
using TNO.Kafka;
using TNO.Kafka.Models;
using TNO.Services;
using TNO.Services.Reporting;
using TNO.Services.Reporting.Config;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Config;

namespace TNO.Test.Services.Reporting;

/// <summary>
/// Each send of a report requests one link grant and adds it to the emailed links; the saved body never holds it.
/// </summary>
public class ReportLinkGrantSendTest
{
    const long InstanceId = 66842;
    const string Link = "https://mmi.gov.bc.ca/report/instances/66842/view";
    static readonly string Body = $"<a href=\"{Link}\" target=\"_blank\">View this report as a web page</a>";

    private sealed class Clock : TimeProvider
    {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => 0;
    }

    private sealed class CapturedLog : ILogger<ReportingManager>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class Manager : ReportingManager
    {
        public Manager(IKafkaListener<string, ReportRequestModel> listener, IApiService api, IReportEngine engine, IChesService ches, ILogger<ReportingManager> logger, Uri? subscriberAppUrl)
            : base(listener, api, new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "service@test.com")])), engine, ches,
                Microsoft.Extensions.Options.Options.Create(new ChesOptions()), Microsoft.Extensions.Options.Options.Create(new JsonSerializerOptions()),
                Microsoft.Extensions.Options.Options.Create(new ReportingOptions { Topics = "reporting", RetryDelayMS = 0 }), logger, new Clock(),
                Microsoft.Extensions.Options.Options.Create(new TemplateOptions { SubscriberAppUrl = subscriberAppUrl }))
        { }

        public Task Handle(ConsumeResult<string, ReportRequestModel> message) => HandleMessageAsync(message);
    }

    private static ConsumeResult<string, ReportRequestModel> Message() => new()
    {
        Topic = "reporting",
        Partition = new Partition(0),
        Offset = new Offset(100),
        Message = new Message<string, ReportRequestModel>
        {
            Key = "report-591",
            Value = new ReportRequestModel { ReportId = 591, ReportInstanceId = InstanceId, Destination = ReportDestination.ReportingService, SendToSubscribers = true },
        },
    };

    /// <summary>
    /// A report with one full text subscriber and one link only subscriber, its unsent instance, and a template engine that produces the footer link.
    /// </summary>
    private sealed class Fixture : IDisposable
    {
        private readonly HttpClient _http = new();
        public Mock<IApiService> Api { get; } = new();
        public ReportInstanceModel Instance { get; }
        public List<string> Sent { get; } = [];
        public CapturedLog Log { get; } = new();
        public Manager Manager { get; }

        public Fixture(string? subscriberAppUrl = "https://mmi.gov.bc.ca")
        {
            var report = new ReportModel
            {
                Id = 591,
                Name = "Daily",
                Subscribers =
                [
                    new UserReportModel
                    {
                        UserId = 5,
                        ReportId = 591,
                        IsSubscribed = true,
                        Format = TNO.Entities.ReportDistributionFormat.FullText,
                        User = new UserModel { Id = 5, Email = "full@test.com" },
                    },
                    new UserReportModel
                    {
                        UserId = 6,
                        ReportId = 591,
                        IsSubscribed = true,
                        Format = TNO.Entities.ReportDistributionFormat.LinkOnly,
                        User = new UserModel { Id = 6, Email = "link@test.com" },
                    },
                ],
            };
            this.Instance = new ReportInstanceModel { Id = InstanceId, ReportId = 591, Report = report, Version = 1 };
            this.Api.Setup(a => a.OpenClient.Client).Returns(_http);
            this.Api.Setup(a => a.GetReportInstanceAsync(InstanceId)).ReturnsAsync(this.Instance);
            this.Api.Setup(a => a.GetContentForReportInstanceIdAsync(InstanceId)).ReturnsAsync([]);
            this.Api.Setup(a => a.GetReportInstanceChartsAsync(InstanceId, It.IsAny<int?>())).ReturnsAsync([]);
            this.Api.Setup(a => a.GetUserReportInstancesAsync(InstanceId)).ReturnsAsync([]);
            this.Api.Setup(a => a.UpdateReportInstanceAsync(It.IsAny<ReportInstanceModel>(), false))
                .ReturnsAsync((ReportInstanceModel model, bool _) => model);

            var engine = new Mock<IReportEngine>();
            engine.SetReturnsDefault(Task.FromResult(Body));
            var ches = new Mock<IChesService>();
            ches.Setup(c => c.SendEmailAsync(It.IsAny<IEmail>()))
                .Callback<IEmail>(email => this.Sent.Add(email.Body))
                .ReturnsAsync(new EmailResponseModel());
            this.Manager = new Manager(Mock.Of<IKafkaListener<string, ReportRequestModel>>(), this.Api.Object, engine.Object, ches.Object, this.Log,
                subscriberAppUrl == null ? null : new Uri(subscriberAppUrl));
        }

        public void Dispose() => _http.Dispose();
    }

    [Fact]
    public async Task SendEmails_GrantIssued_EmailedLinksCarryTheGrantAndTheSavedBodyDoesNot()
    {
        using var fixture = new Fixture();
        fixture.Api.Setup(a => a.AddReportLinkGrantAsync(InstanceId)).ReturnsAsync(new ReportLinkGrantModel("first-token", DateTime.UtcNow.AddDays(7)));

        await fixture.Manager.Handle(Message());

        Assert.Equal(2, fixture.Sent.Count);
        Assert.All(fixture.Sent, body => Assert.Contains($"href=\"{Link}#g=first-token\"", body));
        Assert.Equal(Body, fixture.Instance.Body);
        fixture.Api.Verify(a => a.AddReportLinkGrantAsync(InstanceId), Times.Once);
        Assert.DoesNotContain(fixture.Log.Entries, entry => entry.Message.Contains("first-token"));
    }

    [Fact]
    public async Task SendEmails_Resend_RequestsANewGrantAndLeavesTheSavedBodyUnchanged()
    {
        using var fixture = new Fixture();
        fixture.Api.SetupSequence(a => a.AddReportLinkGrantAsync(InstanceId))
            .ReturnsAsync(new ReportLinkGrantModel("first-token", DateTime.UtcNow.AddDays(7)))
            .ReturnsAsync(new ReportLinkGrantModel("second-token", DateTime.UtcNow.AddDays(7)));

        await fixture.Manager.Handle(Message());
        await fixture.Manager.Handle(Message());

        fixture.Api.Verify(a => a.AddReportLinkGrantAsync(InstanceId), Times.Exactly(2));
        Assert.Equal(4, fixture.Sent.Count);
        Assert.All(fixture.Sent.Take(2), body => Assert.Contains($"{Link}#g=first-token\"", body));
        Assert.All(fixture.Sent.Skip(2), body => Assert.Contains($"{Link}#g=second-token\"", body));
        Assert.Equal(Body, fixture.Instance.Body);
    }

    [Fact]
    public async Task SendEmails_GrantRequestFails_SendsTheBodiesUnchangedAndLogsAnError()
    {
        using var fixture = new Fixture();
        fixture.Api.Setup(a => a.AddReportLinkGrantAsync(InstanceId)).ThrowsAsync(new HttpRequestException("API unavailable"));

        await fixture.Manager.Handle(Message());

        Assert.Equal([Body, Body], fixture.Sent);
        Assert.Equal(Body, fixture.Instance.Body);
        Assert.Contains(fixture.Log.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("link grant"));
    }

    [Fact]
    public async Task SendEmails_NoGrantIssued_SendsTheBodiesUnchangedAndLogsAnError()
    {
        using var fixture = new Fixture();
        fixture.Api.Setup(a => a.AddReportLinkGrantAsync(InstanceId)).ReturnsAsync((ReportLinkGrantModel?)null);

        await fixture.Manager.Handle(Message());

        Assert.Equal([Body, Body], fixture.Sent);
        Assert.Equal(Body, fixture.Instance.Body);
        Assert.Contains(fixture.Log.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("link grant"));
    }

    [Fact]
    public async Task SendEmails_NoSubscriberAppUrl_RequestsNoGrantAndLogsOneWarning()
    {
        using var fixture = new Fixture(null);

        await fixture.Manager.Handle(Message());

        Assert.Equal([Body, Body], fixture.Sent);
        Assert.Equal(Body, fixture.Instance.Body);
        fixture.Api.Verify(a => a.AddReportLinkGrantAsync(It.IsAny<long>()), Times.Never);
        Assert.Single(fixture.Log.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("link grant"));
        Assert.DoesNotContain(fixture.Log.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("link grant"));
    }
}
