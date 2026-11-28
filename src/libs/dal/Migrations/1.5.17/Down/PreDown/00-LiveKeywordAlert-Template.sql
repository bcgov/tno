DO $$
BEGIN

-- Notification instances sent for live keyword alerts have no content; remove them so content_id can be required again.
DELETE FROM public."notification_instance" WHERE "content_id" IS NULL;

-- Remove the keyword groups' notifications (and their subscribers) and the template.
WITH "groups" AS (
  DELETE FROM public."live_keyword_group" RETURNING "notification_id"
)
DELETE FROM public."notification" WHERE "id" IN (SELECT "notification_id" FROM "groups");

DELETE FROM public."setting" WHERE "name" = 'LiveKeywordAlertTemplateId';
DELETE FROM public."notification_template" WHERE "name" = 'Live Keyword Alert'
  AND NOT EXISTS (SELECT 1 FROM public."notification" n WHERE n."notification_template_id" = public."notification_template"."id");

END $$;
