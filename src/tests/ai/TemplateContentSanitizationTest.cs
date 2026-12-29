using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RazorEngineCore;
using TNO.Core.Html;
using TNO.Entities;
using TNO.TemplateEngine;
using TNO.TemplateEngine.Config;
using TNO.TemplateEngine.Models;
using TNO.TemplateEngine.Models.Notifications;
using TNO.TemplateEngine.Models.Reports;
using ContentVersion = TNO.Entities.Models.ContentVersion;
using EditorContent = TNO.API.Areas.Editor.Models.Content.ContentModel;
using ServicesAVOverview = TNO.API.Areas.Services.Models.AVOverview.ContentModel;
using ServicesContent = TNO.API.Areas.Services.Models.Content.ContentModel;
using ServicesReport = TNO.API.Areas.Services.Models.Report.ContentModel;
using ServicesReportInstance = TNO.API.Areas.Services.Models.ReportInstance.ContentModel;

namespace TNO.Test.AI;

/// <summary>
/// Tests that the content given to templates has the HTML policy applied: rich text for the body
/// and summary, inline text for the headline and byline, and the same for each version; and that
/// plain-text outputs read the stored headline and byline.
/// </summary>
public class TemplateContentSanitizationTest
{
    #region Variables
    private const int OwnerId = 5;

    /// <summary>
    /// A headline with emphasis the inline policy keeps and an element and attribute it removes.
    /// </summary>
    private const string MarkedHeadline = "Council <b>approves</b> <span onclick=\"go()\">budget</span>";

    /// <summary>
    /// A byline with an element the inline policy removes.
    /// </summary>
    private const string MarkedByline = "<a href=\"https://example.com\">Jane Doe</a>";

    /// <summary>
    /// A body with formatting the rich text policy keeps and a script element, an event attribute
    /// and a frame it removes.
    /// </summary>
    private const string MarkedBody = "<p onclick=\"go()\">The <strong>vote</strong> passed.</p><script>var a = 1;</script><iframe src=\"https://example.com\"></iframe>";

    /// <summary>
    /// A summary with a style element the rich text policy removes.
    /// </summary>
    private const string MarkedSummary = "<style>p { color: red }</style><p>Short <em>summary</em>.</p>";

    /// <summary>
    /// A headline whose text looks like markup: plain-text outputs show it as it is stored.
    /// </summary>
    private const string TextHeadline = "AT&T growth <2%";
    #endregion

    #region Helpers
    private static ContentVersion Version() => new(OwnerId)
    {
        Headline = "Owner <i>headline</i><img src=\"https://example.com/a.png\">",
        Byline = "<span>Owner byline</span>",
        Summary = "<p onclick=\"go()\">Owner summary</p>",
        Body = "<p>Owner body</p><object data=\"https://example.com/a\"></object>",
        Edition = "Morning",
        Page = "A1",
    };

    private static Dictionary<int, ContentVersion> Versions() => new() { [OwnerId] = Version() };

    /// <summary>
    /// A model created by each constructor, from a source holding the same marked values.
    /// </summary>
    public static TheoryData<string> Constructors => new()
    {
        nameof(Entities.Content), nameof(EditorContent), nameof(ServicesContent), nameof(ServicesReport), nameof(ServicesReportInstance),
    };

    private static ContentModel Create(string kind, string headline = MarkedHeadline)
    {
        return kind switch
        {
            nameof(Entities.Content) => new ContentModel(new Entities.Content("uid", headline, "source", ContentType.PrintContent, 1, 1)
            {
                Id = 1,
                Byline = MarkedByline,
                Summary = MarkedSummary,
                Body = MarkedBody,
                Versions = Versions(),
            }),
            nameof(EditorContent) => new ContentModel(new EditorContent
            {
                Id = 1,
                ContentType = ContentType.PrintContent,
                Headline = headline,
                Byline = MarkedByline,
                Summary = MarkedSummary,
                Body = MarkedBody,
                Versions = Versions(),
            }),
            nameof(ServicesContent) => new ContentModel(new ServicesContent
            {
                Id = 1,
                ContentType = ContentType.PrintContent,
                Headline = headline,
                Byline = MarkedByline,
                Summary = MarkedSummary,
                Body = MarkedBody,
                Versions = Versions(),
            }),
            nameof(ServicesReport) => new ContentModel(new ServicesReport
            {
                Id = 1,
                ContentType = ContentType.PrintContent,
                Headline = headline,
                Byline = MarkedByline,
                Summary = MarkedSummary,
                Body = MarkedBody,
                Versions = Versions(),
            }),
            nameof(ServicesReportInstance) => new ContentModel(new ServicesReportInstance
            {
                Id = 1,
                ContentType = ContentType.PrintContent,
                Headline = headline,
                Byline = MarkedByline,
                Summary = MarkedSummary,
                Body = MarkedBody,
                Versions = Versions(),
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
    #endregion

    #region Tests
    [Theory]
    [MemberData(nameof(Constructors))]
    public void Constructor_AppliesPolicyToContentFields(string kind)
    {
        var model = Create(kind);

        Assert.Equal(HtmlPolicy.SanitizeInlineText(MarkedHeadline), model.Headline);
        Assert.Equal(HtmlPolicy.SanitizeInlineText(MarkedByline), model.Byline);
        Assert.Equal(HtmlPolicy.SanitizeRichText(MarkedSummary), model.Summary);
        Assert.Equal(HtmlPolicy.SanitizeRichText(MarkedBody), model.Body);
        Assert.Contains("<b>approves</b>", model.Headline);
        Assert.Contains("<strong>vote</strong>", model.Body);
        Assert.DoesNotContain("onclick", model.Headline + model.Body);
        Assert.DoesNotContain("<script", model.Body);
        Assert.DoesNotContain("<iframe", model.Body);
        Assert.DoesNotContain("<style", model.Summary);
        Assert.DoesNotContain("<a ", model.Byline);
    }

    [Theory]
    [MemberData(nameof(Constructors))]
    public void Constructor_AppliesPolicyToVersions(string kind)
    {
        var model = Create(kind);
        var source = Version();
        var version = model.Versions[OwnerId];

        Assert.Equal(OwnerId, version.OwnerId);
        Assert.Equal(HtmlPolicy.SanitizeInlineText(source.Headline), version.Headline);
        Assert.Equal(HtmlPolicy.SanitizeInlineText(source.Byline), version.Byline);
        Assert.Equal(HtmlPolicy.SanitizeRichText(source.Summary), version.Summary);
        Assert.Equal(HtmlPolicy.SanitizeRichText(source.Body), version.Body);
        Assert.Equal("Morning", version.Edition);
        Assert.Equal("A1", version.Page);
        Assert.DoesNotContain("<img", version.Headline);
        Assert.DoesNotContain("<object", version.Body);
    }

    [Fact]
    public void Constructor_LeavesSourceVersionsUnchanged()
    {
        var source = new ServicesContent { Id = 1, Headline = "Headline", Versions = Versions() };
        var original = source.Versions[OwnerId];

        var model = new ContentModel(source);

        Assert.NotSame(original, model.Versions[OwnerId]);
        Assert.Equal(Version().Body, original.Body);
        Assert.Equal(Version().Headline, original.Headline);
    }

    [Fact]
    public void AVOverviewConstructor_AppliesPolicyToBody()
    {
        var model = new ContentModel(new ServicesAVOverview { Id = 1, Body = MarkedBody });

        Assert.Equal(HtmlPolicy.SanitizeRichText(MarkedBody), model.Body);
        Assert.DoesNotContain("<script", model.Body);
    }

    [Theory]
    [MemberData(nameof(Constructors))]
    public void HeadlineWithoutMarkup_IsUnchanged(string kind)
    {
        var headline = "AT&T & others respond \"quickly\" > expected";
        var model = Create(kind, headline);

        Assert.Same(headline, model.Headline);
        Assert.Same(headline, model.PlainHeadline);
    }

    [Fact]
    public void TemplateHelpers_ReturnCleanedOwnerVersion()
    {
        var model = Create(nameof(ServicesReport));
        var context = new ReportEngineContentModel { OwnerId = OwnerId };
        var source = Version();

        Assert.Equal(HtmlPolicy.SanitizeInlineText(source.Headline), model.GetHeadline(context));
        Assert.Equal(HtmlPolicy.SanitizeInlineText(source.Byline), model.GetByline(context));
        Assert.Equal(HtmlPolicy.SanitizeRichText(source.Summary), model.GetSummary(context));
        Assert.Equal(HtmlPolicy.SanitizeRichText(source.Body), model.GetBody(context));
        Assert.DoesNotContain("onclick", model.GetSummary(context));
        Assert.DoesNotContain("<object", model.GetBody(context));
    }

    [Fact]
    public void PlainText_KeepsStoredValues()
    {
        var model = Create(nameof(ServicesContent), TextHeadline);

        Assert.Equal("AT&amp;T growth &lt;2%", model.Headline);
        Assert.Equal(TextHeadline, model.PlainHeadline);
        Assert.Equal(MarkedByline, model.PlainByline);

        var copy = model.WithPlainText();
        Assert.NotSame(model, copy);
        Assert.Equal(TextHeadline, copy.Headline);
        Assert.Equal(MarkedByline, copy.Byline);
        Assert.Equal(model.Body, copy.Body);
        Assert.Equal("AT&amp;T growth &lt;2%", model.Headline);
    }

    [Fact]
    public void PlainText_IsHeadlineWhenModelIsBuiltDirectly()
    {
        var model = new ContentModel { Headline = TextHeadline, Byline = "Jane Doe" };

        Assert.Equal(TextHeadline, model.PlainHeadline);
        Assert.Equal("Jane Doe", model.PlainByline);
    }

    [Fact]
    public async Task NotificationSubject_IsStoredHeadline()
    {
        var engine = new NotificationEngine(
            new TemplateEngine<NotificationEngineContentModel>(new RazorEngine(), NullLogger<TemplateEngine<NotificationEngineContentModel>>.Instance),
            new TemplateEngine<NotificationEngineLiveAlertModel>(new RazorEngine(), NullLogger<TemplateEngine<NotificationEngineLiveAlertModel>>.Instance),
            null!,
            Options.Create(new TemplateOptions()),
            NullLogger<NotificationEngine>.Instance);
        var notification = new TNO.API.Areas.Services.Models.Notification.NotificationModel
        {
            Template = new TNO.API.Areas.Services.Models.Notification.NotificationTemplateModel { Id = 1, Subject = "@Content.Headline" },
        };
        var content = Create(nameof(ServicesContent), TextHeadline);

        var subject = await engine.GenerateNotificationSubjectAsync(notification, content);

        Assert.Equal(TextHeadline, subject);
        Assert.Equal("AT&amp;T growth &lt;2%", content.Headline);
    }

    [Fact]
    public void CollectionList_EncodesStoredHeadlineOnce()
    {
        var html = CollectionOnlyReport.Render("Report",
        [
            new ReportSectionModel { Name = "news", IsEnabled = true, Settings = new(), Content = [Create(nameof(ServicesReport), TextHeadline)] },
        ]);

        Assert.Contains("<li>AT&amp;T growth &lt;2%</li>", html);
    }

    [Fact]
    public void ReportAIStories_ReadStoredHeadlineAndByline()
    {
        var model = Create(nameof(ServicesReport), TextHeadline);

        var stories = ReportAISectionGenerator.BuildStories(
            [new ReportSectionModel { Name = "news", IsEnabled = true, Settings = new(), Content = [model] }],
            null,
            false);

        var story = Assert.Single(stories);
        Assert.Equal(TextHeadline, story.Headline);
        Assert.Equal(MarkedByline, story.Fields!["byline"]);
    }
    #endregion
}
