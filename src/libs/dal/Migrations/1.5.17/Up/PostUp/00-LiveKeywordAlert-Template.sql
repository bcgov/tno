DO $$
BEGIN

-- The template used by the notification of every live keyword group.
-- @Content is a TNO.TemplateEngine.Models.Notifications.LiveAlertModel.
IF NOT EXISTS (SELECT 1 FROM public."notification_template" WHERE "name" = 'Live Keyword Alert') THEN
INSERT INTO public."notification_template" (
  "name"
  , "description"
  , "subject"
  , "body"
  , "is_enabled"
  , "is_public"
  , "sort_order"
  , "created_by"
  , "updated_by"
) VALUES (
  'Live Keyword Alert' -- name
  , 'Sent when a live event transcript mentions a keyword group. Used by every live keyword group.' -- description
  , '@inherits RazorEngineCore.RazorEngineTemplateBase<TNO.TemplateEngine.Models.Notifications.NotificationEngineLiveAlertModel>
LIVE NOW: "@Content.Keyword" mentioned in @Content.EventName' -- subject
  , '@inherits RazorEngineCore.RazorEngineTemplateBase<TNO.TemplateEngine.Models.Notifications.NotificationEngineLiveAlertModel>
@using System
@using System.Web
@{
  var tz = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
  var matchedOn = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(@Content.MatchedOn, DateTimeKind.Utc), tz);
}
<div style="font-family: Arial, sans-serif;">
  <h2 style="margin-bottom: 0.25em;">@Content.EventName is live</h2>
  <div style="color: #555;">Your keyword group <strong>@Content.GroupName</strong> matched <strong>"@Content.Keyword"</strong> at @matchedOn.ToString("h:mm tt").</div>
  <blockquote style="border-left: 4px solid #fcba19; margin: 1em 0; padding: 0.5em 1em; background: #f7f7f7;">@Content.Excerpt</blockquote>
  <p>This event is relevant to topics you follow. <a href="@Content.LiveEventUrl">Listen live now</a>.</p>
  <p style="font-size: 0.8em; color: #777;">You receive this alert once per event for this keyword group. Manage keyword groups on the Live Events page.</p>
</div>' -- body
  , true -- is_enabled
  , false -- is_public
  , 0 -- sort_order
  , '' -- created_by
  , '' -- updated_by
);
END IF;

-- The setting the API reads to find the template when it creates a keyword group's notification.
IF NOT EXISTS (SELECT 1 FROM public."setting" WHERE "name" = 'LiveKeywordAlertTemplateId') THEN
INSERT INTO public."setting" (
  "name"
  , "description"
  , "value"
  , "is_enabled"
  , "sort_order"
  , "created_by"
  , "updated_by"
) VALUES (
  'LiveKeywordAlertTemplateId' -- name
  , 'The notification template used for live keyword group alerts.' -- description
  , (SELECT "id"::text FROM public."notification_template" WHERE "name" = 'Live Keyword Alert' ORDER BY "id" LIMIT 1) -- value
  , true -- is_enabled
  , 0 -- sort_order
  , '' -- created_by
  , '' -- updated_by
);
END IF;

END $$;
