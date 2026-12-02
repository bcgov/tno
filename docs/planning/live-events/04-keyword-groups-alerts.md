# Phase 4 — Keyword groups and alerts

Users manage keyword groups and who receives them. Matches are highlighted live, and the first match of
each group in an event sends one notification to the group's subscribers.

Depends on phases 1–3.

## Scope

In: entities and **migration B**, matcher (C# and TypeScript), keyword group service and API, alert
creation, notification service branch and template, UI, tests.

## Data (migration B)

- `live_keyword_group` with a unique FK to an owned `notification` (`AlertOnIndex = false`, no `Query`,
  `OwnerId` = group owner, template = the seeded live-alert template).
- `live_keyword_alert`, unique on (`live_keyword_group_id`, `live_event_id`).
- `notification_instance.content_id` nullable; add `live_keyword_alert_id`; check constraint that
  exactly one is set.
- PostUp SQL (idempotent, `ON CONFLICT DO NOTHING`): default "Live keyword alert" `notification_template`
  and a `setting` pointing at it.

## Matching

`LiveKeywordMatcher.Match(text, groups)`: case- and accent-insensitive, punctuation ignored, whole word
or phrase, no stemming, ANY term. Runs on final lines over a rolling window of the last few lines so a
phrase can span a line break. The TypeScript `findKeywordMatches` implements the same rules for
highlighting; both are tested against one shared JSON vector file.

## Alert flow (API, inside add-transcript)

1. Persist the line, publish `live-transcript`.
2. Match against enabled groups.
3. For each matched group, insert `live_keyword_alert` (excerpt = matching line + two preceding). A
   unique violation means the group already alerted for this event — stop.
4. Produce `notify` with `LiveKeywordAlertId`; on produce failure delete the alert row so the next match
   retries.
5. Send `live-keyword-alert` to the group's subscribed users (in-app badge and toast).

## Notification service

- `NotificationRequestModel.LiveKeywordAlertId`.
- New first branch in `NotificationManager.ProcessNotificationAsync`: services endpoint returns the alert,
  event and group notification → recipients via `GetNotificationSubscribersAsync` → render with
  `NotificationEngineLiveAlertModel` → CHES → `NotificationInstance` with `LiveKeywordAlertId`.
- Skip if the event ended more than `MaxAlertDelay` ago.
- Guard the `NotificationId`-only branch against live-group notifications.
- Audit every query, DTO and UI that assumes `NotificationInstance.ContentId` is set.

## UI

- Keyword group management on the Live Events page side panel (and a full page if the designer prefers):
  name, keywords (list of rows), enabled; Formik + shared components.
- Subscribers: owner adds users by email (report pattern); others can self-unsubscribe
  (`IsSubscribed = false`).
- Highlight matches in the transcript client-side; "alert sent" badge and app-wide toast linking to the
  event on `live-keyword-alert`.

## Tasks

| Task | Files | Rating |
| --- | --- | --- |
| Entities, configuration, migration B, PostUp template + setting | `src/libs/entities/LiveKeyword*.cs`, `NotificationInstance.cs`, `src/libs/dal/Configuration/`, migration | standard |
| `LiveKeywordMatcher` + tests | `src/libs/core/Text/LiveKeywordMatcher.cs` | simple |
| `findKeywordMatches` + tests (shared vectors) | `src/app/src/shared/utils/findKeywordMatches.ts` | simple |
| `LiveKeywordGroupService` (CRUD keeps the owned `Notification` in step; subscribers via `UserNotification`) and alert flow | `src/libs/dal/Services/LiveKeyword*`, `LiveEventService` | complex |
| Subscriber `LiveKeywordGroupController` (my groups, CRUD, `PUT {id}/subscribers`, unsubscribe) | `src/api/Areas/Subscriber/Controllers/` | standard |
| Services endpoint for alert details; `NotificationRequestModel` field | `src/api/Areas/Services/Controllers/`, `src/libs/kafka/Models/NotificationRequestModel.cs` | standard |
| Template model + engine methods | `src/libs/template/Models/Notifications/`, `src/libs/template/NotificationEngine.cs` | standard |
| Notification service branch, guards, `ContentId` audit, tests | `src/services/notification/**`, `src/tests/services` | complex |
| Keyword group UI, subscribers, highlight, badge, toast | `src/app/src/subscriber/features/live-events/keywords/**` | standard |

## Verification

- Matcher vectors pass in both languages.
- Dedupe: two matching lines for the same group in one event → one `live_keyword_alert`, one email.
- Local: a group owned by user A with user B subscribed; matching speech during a Live event → exactly
  one email to each (check `notification_instance`), badge and toast in the UI; the link opens
  `/live-events/{id}` (via login when signed out).
- Existing content notifications still send (regression).
