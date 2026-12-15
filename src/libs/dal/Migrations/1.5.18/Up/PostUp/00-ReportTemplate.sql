DO $$
BEGIN

-- Custom Report: the story "top" link goes to the top of the table of contents (or the report when it has none).
UPDATE public."report_template" SET
    "body" = '@inherits RazorEngineCore.RazorEngineTemplateBase<TNO.TemplateEngine.Models.Reports.ReportEngineContentModel>
@using System
@using System.Collections.Generic
@using System.Linq
@using TNO.Entities
@using TNO.TemplateEngine
@{
  var pageBreak = Settings.Sections.UsePageBreaks ? "page-break-after: always;" : "";
  var utcOffset = ReportExtensions.GetUtcOffset(System.DateTime.Now, "America/Vancouver");
  var hasImages = Sections.Any(section => section.Value.SectionType == TNO.Entities.ReportSectionType.Image || section.Value.SectionType == TNO.Entities.ReportSectionType.Data);
  var hasAI = Sections.Any(section => section.Value.SectionType == TNO.Entities.ReportSectionType.AI);
  var subscriberAppUrl = @SubscriberAppUrl?.ToString();
}

<style>
  a { text-decoration:none; }
  div, p {
    word-wrap: break-word;
    overflow-wrap: break-word;
  }

</style>

<center><div style="margin-bottom: 25px; color:#FFFFF6;"><img src="@($"{subscriberAppUrl}assets/reports/MMI_logo_white.png")" width="600"></div></center>

@* This is the Do Not Forward disclaimer *@
<div><p style="background-color: #FFF7E1; color: #876503; text-align: center; font-size: 1em; font-weight: 700; line-height: 1.1em; letter-spacing: 0.08px; padding: 10px 0px; margin: 6px 0px 20px 0px;">DO NOT FORWARD THIS REPORT IN FULL &mdash; OR IN PART &mdash;  TO ANYONE</p></div>

<a id="top" name="top">
  <h1 style="color: #971D29; font-size: 30px; line-height: 34px; margin: 0px; border-bottom: #971D29 1px solid;">@Settings.Subject.Text</h1>
  <div style="font-size:22px; font-weight:500;"><p>@(Settings.Subject.ShowTodaysDate ? $" {ReportExtensions.GetTodaysDate():dd-MMM-yyyy}" : "")</p></div>
</a>

@if (Content.Count() == 0 && !ViewOnWebOnly && !hasImages && !hasAI)
{
  <p>There is no content in this report.</p>
}
@if (!ViewOnWebOnly)
{
  // Stories are anchored by their content id rather than by their position, so a link
  // resolves wherever the story sits in the report.  The same story can appear in more
  // than one section, so each rendering of it is anchored as {section id}-{content id}
  // and the table of contents, the back link and previous/next use that - a reader
  // clicking a story in one section lands on that section''s copy of it.
  // The first rendering also carries the plain {content id} anchor, which is the one an
  // AI section links to.
  // Walk the sections first to collect the order the stories are rendered in, which is
  // what previous/next navigate.
  var renderedItems = new List<string>();
  foreach (var storySection in Sections.Where(s => s.Value.IsEnabled
    && s.Value.SectionType == ReportSectionType.Content
    && (s.Value.Settings.ShowFullStory || s.Value.Settings.ShowImage)))
  {
    foreach (var storyContent in storySection.Value.Content)
    {
      // Mirrors the render condition below: an image-only section renders an item
      // only when it actually has an image to show.
      var hasStoryImage = storySection.Value.Settings.ShowImage
        && (!String.IsNullOrEmpty(storyContent.ImageContent)
          || !String.IsNullOrEmpty(storyContent.FileReferences.FirstOrDefault()?.Path)
          || ReportExtensions.GetBody(storyContent, Model).Contains("<img"));
      if (storySection.Value.Settings.ShowFullStory || hasStoryImage)
      {
        renderedItems.Add($"{storySection.Value.Id}-{storyContent.Id}");
      }
    }
  }
  var storyAnchors = new HashSet<long>();
  // The "top" link on each story goes to the top of the report''s table of contents: the
  // first Table of Contents section that renders (the skip conditions below), or the top
  // of the report when there is none.
  var tocSection = Sections.FirstOrDefault(s => s.Value.IsEnabled
    && s.Value.SectionType == ReportSectionType.TableOfContents
    && !(!s.Value.Content.Any() && s.Value.Settings.HideEmpty)).Value;
  var topAnchor = tocSection != null ? "toc-top" : "top";
  var startChartGroup = -1;
  var endChartGroup = false;
  for (var index = 0; index < Sections.Count(); index++)
  {
    var section = Sections.ElementAt(index);
    KeyValuePair<string, TNO.TemplateEngine.Models.Reports.ReportSectionModel>? nextSection = index + 1 < Sections.Count() ? Sections.ElementAt(index+1) : null;
    var sectionContent = section.Value.Content.ToArray();

    if (!section.Value.IsEnabled) continue;
    if (sectionContent.Length == 0 && section.Value.Settings.HideEmpty
      && section.Value.SectionType != TNO.Entities.ReportSectionType.Image
      && section.Value.SectionType != TNO.Entities.ReportSectionType.Data
      && section.Value.SectionType != TNO.Entities.ReportSectionType.AI) continue;

    // Horizontal Chart is if this section and the next section is a Media Analytics chart.
    var horizontalCharts = section.Value.SectionType == ReportSectionType.MediaAnalytics && section.Value.Settings.Direction == "row"
      && nextSection != null && nextSection?.Value.SectionType == ReportSectionType.MediaAnalytics;
    startChartGroup = (horizontalCharts && startChartGroup == -1) ? index : startChartGroup;
    endChartGroup = section.Value.SectionType == ReportSectionType.MediaAnalytics &&
      (nextSection == null || nextSection?.Value.SectionType != ReportSectionType.MediaAnalytics);

    if (startChartGroup == index)
    {
      @:<div style="@pageBreak"><table><tr>
    }

    if (!horizontalCharts && !endChartGroup)
    {
      @:<div style="@pageBreak">
    }
    else
    {
      @:<td style="padding:1rem;">
    }

    @if (tocSection != null && section.Value.Id == tocSection.Id)
    {
      <a id="toc-top" name="toc-top"></a>
    }

    @if (!String.IsNullOrEmpty(section.Value.Settings.Label))
    {
      <div style="color:#41393B; width:100%; background-color:#F0EEEE; margin: 20px 0px 10px 0px; padding: 4px"> <h2 font-size="16px"><a id="section-@section.Value.Id" name="section-@section.Value.Id">@section.Value.Settings.Label</a></h2></div>
    }

    @if (!String.IsNullOrEmpty(section.Value.Description))
    {
      <div style="font-size: 16px; line-height: 110%; margin-bottom: 10px;">@section.Value.Description</div>
    }

    @if (section.Value.SectionType == ReportSectionType.TableOfContents)
    {
      @* TABLE OF CONTENTS SECTION *@
      @foreach (var tableSection in Sections.Where(s => new [] {ReportSectionType.Content, ReportSectionType.Gallery, ReportSectionType.Text, ReportSectionType.Image}.Contains(s.Value.SectionType)))
      {
        if ((!tableSection.Value.Settings.InTableOfContents.HasValue || tableSection.Value.Settings.InTableOfContents.Value)
          && (!tableSection.Value.Settings.HideEmpty || tableSection.Value.Content.Any()) && tableSection.Value.IsEnabled)
        {
          <div>
            <div style="border-bottom:1px solid #675f62; margin: 2px 0 4px 0;">
              <a style="color:#41393B; text-decoration:none;" href="#section-@tableSection.Value.Id"><strong>@tableSection.Value.Settings.Label</strong></a>
            </div>

            @if (section.Value.Settings.ShowHeadlines && tableSection.Value.Content.Any() && tableSection.Value.SectionType != ReportSectionType.Gallery)
            {
              <div style="margin: 10px 0 1em 24px; padding:0;">
                @foreach (var content in tableSection.Value.Content)
                {
                 var summary = ReportExtensions.GetSummaryWithExternalStory(content, Model);

                  <div style="vertical-align:center; margin-bottom:4px ;">
                    <a id="toc-item-@(tableSection.Value.Id)-@content.Id" name="toc-item-@(tableSection.Value.Id)-@content.Id"></a>
                    @ReportExtensions.GetFullHeadline(content, Model, utcOffset, true, $"#item-{tableSection.Value.Id}-{content.Id}", "", true) @summary
                  </div>
                }
              </div>
            }
          </div>
        }
      }
    }
    else if (section.Value.SectionType == ReportSectionType.Text)
    {
      @* TEXT SECTION *@
    }
    else if (section.Value.SectionType == ReportSectionType.Content)
    {
      @* STORY CONTENT SECTION *@
      if (section.Value.Settings.ShowHeadlines)
      {
        if (section.Value.Settings.GroupBy != "")
        {
          var contentGroupings = sectionContent.GetContentGroupings(section.Value.Settings.GroupBy);
          <ul style="margin:0; margin-left: 15px; padding:0;">
            @foreach(KeyValuePair<string, List<long>> contentGroup in contentGroupings)
            {
              <li>@section.Value.Settings.GroupBy = @contentGroup.Key</li>
              <ul style="margin:0; margin-left: 15px; padding:0;">
                @foreach(long contentId in contentGroup.Value)
                {
                  var content = sectionContent.FirstOrDefault(c => c.Id == contentId);
                  if (section.Value.Settings.ShowFullStory)
                  {
                    <li>@ReportExtensions.GetFullHeadline(content, Model, utcOffset, true, $"#item-{section.Value.Id}-{contentId}", "", true)</li>
                  }
                  else
                  {
                    <li>@ReportExtensions.GetFullHeadline(content, Model, utcOffset, true, "", "_blank", true)</li>
                  }
                }
              </ul>
            }
          </ul>
        }
        else
        {
          <ul style="margin:0; margin-left: 15px; padding:0;">
            @foreach (var content in sectionContent)
            {
              @if (section.Value.Settings.ShowFullStory)
              {
                <li>@ReportExtensions.GetFullHeadline(content, Model, utcOffset, true, $"#item-{section.Value.Id}-{content.Id}", "", true)</li>
              }
              else
              {
                <li>@ReportExtensions.GetFullHeadline(content, Model, utcOffset, true, "", "_blank", true)</li>
              }
            }
          </ul>
        }
      }

      @* FULL STORIES *@
      @if (section.Value.Settings.ShowFullStory || section.Value.Settings.ShowImage)
      {
        for (var i = 0; i < sectionContent.Length; i++)
        {
          var content = sectionContent[i];
          if (Settings.Content.HighlightKeywords) ReportExtensions.MarkKeywords(section.Value, content);
          var sentiment = ReportExtensions.GetSentiment(content, Model, true);
          var headline = ReportExtensions.GetHeadline(content, Model);
          var body = ReportExtensions.GetBody(content, Model);
          var byline= ReportExtensions.GetByline(content, Model);
          var itemAnchor = $"{section.Value.Id}-{content.Id}";
          var renderPosition = renderedItems.IndexOf(itemAnchor);
          var hasPrev = renderPosition > 0;
          var prev = hasPrev ? renderedItems[renderPosition - 1] : "";
          var hasNext = renderPosition >= 0 && (renderPosition + 1) < renderedItems.Count;
          var next = hasNext ? renderedItems[renderPosition + 1] : "";
          var sourceUrl = ReportExtensions.GetSourceUrl(content, Model);
          var isPrivate = ReportExtensions.IsPrivate(content, Model);
          if (!section.Value.Settings.ShowImage) {
              body = ReportExtensions.StripHtmlImages(body);
          }

          var containImage = body.Contains("<img");
          var filePath = content.FileReferences.FirstOrDefault()?.Path;
          var imageUrl = content.GetImageUrl(subscriberAppUrl);
          var hasImageToDisplay = ((!string.IsNullOrEmpty(content.ImageContent) || !string.IsNullOrEmpty(filePath)) && section.Value.Settings.ShowImage) || containImage;

          /**
            * Checks if there is no image to display and the section settings do not allow showing the full story.
            * If both conditions are true, the loop will continue to the next iteration.
            */

          if (!hasImageToDisplay && !section.Value.Settings.ShowFullStory)
          {
            continue;
          }
          <div style="display: flex; align-items: center;">
            <a id="item-@itemAnchor" name="item-@itemAnchor"></a>
            @if (storyAnchors.Add(content.Id))
            {
              <a id="item-@content.Id" name="item-@content.Id"></a>
            }
          </div>
          <div class="story_separator" style="margin:20px 0 4px 0;" >
            <hr />
          </div>

          @* SECTION & NAVIGATION LINKS *@
          <table width="100%" margin-bottom="25px">
            <tr style="font-size: 12px;">
              <td align="left">
                <span style="border: none; padding:4px 6px; background-color: #FEE2E5; text-transform: uppercase; font-size:.8rem;"><a id="section-@section.Value.Id" name="section-@section.Value.Id" style="text-decoration:none;">@section.Value.Settings.Label</a></span>
              </td>

              <td align="right">
                <span style="border: 1px solid #ccc; padding:4px 6px; text-transform: uppercase;">
                  <span><a style="text-decoration:none; color: #6750a4; " href="#toc-item-@itemAnchor">Back</a></span>
                  <span> | <a style="text-decoration:none; color: #6750a4; " href="#@topAnchor">top</a></span>
                  @if (hasPrev )
                  {
                  <span> | <a style="text-decoration:none; color: #6750a4; " href="#item-@prev">previous</a></span>
                  }
                  @if (hasNext )
                  {
                  <span> | <a style="text-decoration:none; color: #6750a4; " href="#item-@next">next</a></span>
                  }
                </span>
              </td>
            </tr>
          </table>

          <h3 style="margin:16px 0px 10px 0px;">@(String.IsNullOrEmpty(sentiment) ? "" : $"{sentiment} ")@headline</h3>
          <div style="padding: 2px 0px 8px 12px; width:100%; border-bottom:1px solid #E8E9F1; color:#584C50; font-size:.85rem; line-height:.9rem; text-transform:uppercase; margin-bottom:16px;">
            <div style="display: block; font-size: 14px; line-height: 110%;">
              <strong style="text-transform:none;">@(String.IsNullOrEmpty(content.Source?.Name) ? content.OtherSource : content.Source?.Name)</strong><br/>
              <strong>@content.PublishedOn?.AddHours(utcOffset).ToString("dddd, MMMM d yyyy")</strong><br/>
              @if (!string.IsNullOrWhiteSpace(content.Page))
              {
                <span>Page @content.Page</span><br/>
              }
              @if (!string.IsNullOrWhiteSpace(byline) && Settings.Headline.ShowByline)
              {
                <span>By @byline</span><br/>
              }
            </div>
          </div>
          @if (!String.IsNullOrEmpty(body))
          {
            <div style="font-size:1em; margin-bottom: 10px;text-align:left;">@body</div>
          }
          @if (hasImageToDisplay)
          {
            if (!string.IsNullOrEmpty(content.ImageContent) && section.Value.Settings.ShowImage)
            {
              var src = $"data:{content.ContentType};base64," + content.ImageContent;
              <div><img src="@src" alt="@content.FileReferences.FirstOrDefault()?.FileName" /></div>
            }
            else if (!string.IsNullOrEmpty(imageUrl) && section.Value.Settings.ShowImage)
            {
              <div><img src="@(imageUrl)" alt="@content.Headline" /></div>
            }
          }
          @if (Settings.Content.ShowLinkToStory && !isPrivate)
          {
            @* LINK TO STORY ON WEBSITE *@
            <div>
              <span style="font-size: .85em; text-transform:uppercase; vertical-align: middle; background-color:#FFF; border:#ccc 1px solid; margin:20 auto; padding:6px 10px;">
                <a href="@($"{ViewContentUrl}{content.Id}")" target="_blank" style="color: #6750a4; text-decoration: none;">View Article <img height="14" style="max-width: 14px; height: 14px;" valign="absmiddle" src="@($"{subscriberAppUrl}assets/reports/follow_link.png")"></a>
              </span>
            </div>
          }
          else if (Settings.Content.ShowLinkToStory)
          {
            <div>
              <span style="font-size: .85em; text-transform:uppercase; vertical-align: middle; background-color:#FFF; border:#ccc 1px solid; margin:20 auto; padding:6px 10px;">
                <a rel="noreferrer" href="@($"{sourceUrl}")" target="_blank" style="color: #6750a4; text-decoration: none;">View Article (external site)<img height="14" style="max-width: 14px; height: 14px;" valign="absmiddle" src="@($"{subscriberAppUrl}assets/reports/follow_link.png")"></a>
              </span>
            </div>
          }
          <div style="text-align: right; margin-top: 20px;">
            <a href="#item-@itemAnchor" style="background-color:#6750A4; color:#FFFFFF; padding:5px 10px; text-decoration:none; border-radius:5px;">To Article Top</a>
          </div>

        }
      }
    }
    else if (section.Value.SectionType == ReportSectionType.MediaAnalytics)
    {
      @* Media Analytics Section *@
      foreach (var chart in section.Value.ChartTemplates)
      {
        <img alt="@chart.SectionSettings.AltText" src="@chart.Uid" />
      }
    }
    else if (section.Value.SectionType == ReportSectionType.Gallery)
    {
      @* Gallery Section *@
      if (section.Value.Settings.Direction == "row" && section.Value.Settings.ShowImage)
      {
        <div style="display:flex;flex-wrap:wrap;">
          @for (var i = 0; i < sectionContent.Length; i++)
          {
            var content = sectionContent[i];
            var imageUrl = content.GetImageUrl(subscriberAppUrl);

            if (!string.IsNullOrEmpty(content.ImageContent))
            {
              var src = $"data:{content.ContentType};base64," + content.ImageContent;
              var fileName = content.FileReferences.FirstOrDefault()?.FileName ?? content.Id.ToString();
              <img style="height:min-content" src="@src" alt="@fileName" />
            }
            else if (!string.IsNullOrEmpty(imageUrl))
            {
              <img style="height:min-content" src="@(imageUrl)" alt="@content.Headline" />
            }
          }
        </div>
      }
      else if (section.Value.Settings.ShowImage)
      {
        for (var i = 0; i < sectionContent.Length; i++)
        {
          var content = sectionContent[i];
          var imageUrl = content.GetImageUrl(subscriberAppUrl);

          if (!string.IsNullOrEmpty(content.ImageContent))
          {
            var src = $"data:{content.ContentType};base64," + content.ImageContent;
            var fileName = content.FileReferences.FirstOrDefault()?.FileName ?? content.Id.ToString();
            <div><img style="height:min-content" src="@src" alt="@fileName" /></div>
          }
          else if (!string.IsNullOrEmpty(imageUrl))
          {
            <div><img style="height:min-content" src="@(imageUrl)" alt="@content.Headline" /></div>
          }
        }
      }
    }
    else if (section.Value.SectionType == ReportSectionType.Image)
    {
      @* IMAGE SECTION *@
      var src = !System.String.IsNullOrWhiteSpace(section.Value.Settings.UrlCache) ? section.Value.Settings.UrlCache : section.Value.Settings.Url;
      var alt = section.Value.Settings.Label;
      <div>
        <img style="height:100%;width:100%;max-width:3024px" src="@src" alt="@alt" />
      </div>
    }
    else if (section.Value.SectionType == ReportSectionType.Data)
    {
      @* DATA SECTION *@
      var alt = section.Value.Settings.Label;
      <div>
        @(section.Value.Data)
      </div>
    }
    else if (section.Value.SectionType == ReportSectionType.AI)
    {
      @* AI SECTION *@
      var alt = section.Value.Settings.Label;
      <div>
        @(section.Value.Data)
      </div>
    }

    @if (!horizontalCharts && !endChartGroup)
    {
      @:</div>
    }
    else
    {
      @:</td>
    }
    @if (endChartGroup)
    {
      @:</tr></table></div>
    }
  }
}

@* FOOTER *@
<div style="width:100%">
  <hr style="background-color:#646293; border-width:0;height:1px;line-height:0;width:100%; margin-top:20px; margin-bottom:10px;"/>
  <a style="text-transform:uppercase; color:#fff;" href="@($"{subscriberAppUrl}{(ReportInstanceId.HasValue ? $"report/instances/{ReportInstanceId }" : $"reports/{ReportId}")}/view")" target="_blank">
    <div style="vertical-align:middle; text-align: center; background-color:#6750A4; border:#ccc 1px solid; margin:20px 20px; padding:6px 10px;">
      View this report as a web page
    </div>
  </a>

  <div style="margin-top:20px; background-color:#F5F6F9; color:#6C5D62; text-align: center; font-size: 11px; font-style: normal; font-weight: 500; line-height: 110%; letter-spacing: 0.08px; padding: 10px 0; width:100%;">
    <p>Terms of Use</p>
    <p>
      This summary is a service provided by Government Communications and Public Engagement and is only intended for original addressee. All content is the copyrighted property of a third party creator of the material.
    </p>
    <p>
      <b>Copying, retransmitting, archiving, redistributing, selling, licensing, or emailing the material to any third party or any employee of the Province who is not authorized to access the material is prohibited.</b>
    </p>
  </div>
</div>
',
    "version" = "version" + 1
WHERE "name" = 'Custom Report';

END $$;
