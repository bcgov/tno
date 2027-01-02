/**
 * An excerpt of the output of the seeded custom report template
 * (`src/libs/dal/Migrations/1.5.18/Up/PostUp/00-ReportTemplate.sql`): a leading style block,
 * anchors with ids and names, a table of contents and in-page navigation links.
 */
export const reportTemplateOutput = `<style>
  a { text-decoration:none; }
  div, p {
    word-wrap: break-word;
    overflow-wrap: break-word;
  }
</style>
<center><div style="margin-bottom: 25px; color:#FFFFF6;"><img src="https://mmi.example/assets/reports/MMI_logo_white.png" width="600"></div></center>
<a id="top" name="top">
  <h1 style="color: #971D29; font-size: 30px; line-height: 34px; margin: 0px;">Morning Report</h1>
</a>
<a id="toc-top" name="toc-top"></a>
<div style="color:#41393B; width:100%; background-color:#F0EEEE; padding: 4px"><h2><a id="section-12" name="section-12">Top Stories</a></h2></div>
<div style="border-bottom:1px solid #675f62; margin: 2px 0 4px 0;">
  <a style="color:#41393B; text-decoration:none;" href="#section-12"><strong>Top Stories</strong></a>
</div>
<div style="vertical-align:center; margin-bottom:4px;">
  <a id="toc-item-12-345" name="toc-item-12-345"></a>
  <a href="#item-12-345">Budget tabled</a>
</div>
<div style="display: flex; align-items: center;">
  <a id="item-12-345" name="item-12-345"></a>
</div>
<table width="100%">
  <tr style="font-size: 12px;">
    <td align="right">
      <span><a style="text-decoration:none; color: #6750a4;" href="#toc-item-12-345">Back</a></span>
      <span> | <a style="text-decoration:none; color: #6750a4;" href="#top">top</a></span>
    </td>
  </tr>
</table>
<h3 style="margin:16px 0px 10px 0px;">Budget tabled</h3>
<p>The budget was tabled <a href="https://news.example/story" target="_blank">in the house</a>.</p>`;

/** The same excerpt as a whole document, with its style block in the head. */
export const reportTemplateDocument = `<!DOCTYPE html><html><head><meta charset="utf-8"><style>
  a { text-decoration:none; }
</style></head><body><a id="top" name="top"><h1>Morning Report</h1></a><a href="#top">top</a></body></html>`;

/** The notice a report shows in place of a chart that could not be rendered. */
export const chartUnavailableNotice = `<table class="chart-unavailable" role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="width:100%;max-width:600px;border-collapse:separate;margin:8px 0;">
  <tr>
    <td bgcolor="#F5F5F5" align="left" style="background-color:#F5F5F5;border:1px solid #8A8A8A;border-left:4px solid #6750A4;padding:12px 16px;font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:20px;color:#1F1F1F;text-align:left;">
      <strong style="color:#1F1F1F;">Chart unavailable</strong><br>
      This chart could not be included in this report. The rest of the report is not affected.
    </td>
  </tr>
</table>`;

/**
 * Markup with one example of each kind of element and attribute both profiles remove: script
 * elements, event handler attributes, javascript: URLs, frames, embedded objects and form
 * controls. Each removed part is beside text that stays.
 */
export const unsupportedMarkup = `<p id="kept" onclick="track()">Kept text</p>
<script>track()</script>
<a id="script-link" href="javascript:track()">Script link</a>
<iframe src="https://frame.example/"></iframe>
<object data="https://object.example/file"></object>
<embed src="https://embed.example/file">
<form action="https://form.example/"><input name="q"><button>Send</button><select><option>One</option></select><textarea>Notes</textarea></form>
<img id="kept-image" src="https://images.example/photo.png" onerror="track()" alt="Photo">`;
