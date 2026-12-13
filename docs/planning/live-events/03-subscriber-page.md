# Phase 3 — Subscriber page and hub fix

Subscribers can find live, upcoming and recent events, listen, and read the transcript as it arrives.
The SignalR hub stops accepting anonymous connections.

Depends on phases 1 and 2. No migration.

## Hub

- Remove `[AllowAnonymous]` from `src/api/SignalR/MessageHub.cs` (it overrides `[Authorize]`).
- `JoinRoom` for `live-event-*` requires the subscriber or editor claim.
- New targets in `src/libs/kafka/SignalR/MessageTarget.cs` and
  `src/app/src/shared/hooks/api/constants/MessageTargetKey.ts`: `live-event-updated`,
  `live-transcript`, `live-transcript-interim`, `live-keyword-alert`.

## API

Subscriber `LiveEventController`:

- `GET live-events` — live, upcoming (scheduled), recent (ended within `ReplayUntil`).
- `GET live-events/{id}`.
- `GET live-events/{id}/transcripts?afterSequence=` — backfill on join and after reconnect.
- `GET live-events/{id}/stream/index.m3u8` (`no-store`) and `stream/{sequence}.ts` — S3 proxy, path
  built from the numeric sequence.

## UI

- Routes `/live-events` and `/live-events/:id` in `subscriber/features/router/AppRouter.tsx`
  (`PrivateRoute claims={Claim.subscriber}`); nav item in `subscriber/components/navbar/NavbarItems.tsx`
  with a live indicator driven by `live-event-updated`.
- List page: live now, upcoming, recent (replay).
- Detail page: `LivePlayer`, transcript panel (interim line + finals, auto-scroll, "return to live",
  lines held to the player clock while playing), side panel reserved for keyword groups (phase 4).
- `LivePlayer` wraps **hls.js** (Apache-2.0, new dependency) with the bearer token via `xhrSetup`,
  error recovery, ended/replay states.
- Join `live-event-{id}` through `useApiHub` (rooms are re-joined on reconnect) and backfill transcripts
  after each reconnect.
- Visual design by `claude-designer` before building.

## Tasks

| Task | Files | Rating |
| --- | --- | --- |
| Hub auth fix, room authorization, new targets (C# + TS); verify editor and subscriber still receive existing messages | `src/api/SignalR/MessageHub.cs`, `MessageTarget.cs`, `MessageTargetKey.ts` | standard |
| Subscriber `LiveEventController` | `src/api/Areas/Subscriber/Controllers/LiveEventController.cs` | standard |
| `useApiSubscriberLiveEvents` + `useLiveEvents` (pattern: `useApiSubscriberColleagues` → `useColleagues`) | `src/app/src/shared/hooks/api/subscriber/`, `src/app/src/subscriber/store/hooks/subscriber/` | simple |
| `LivePlayer` + hls.js dependency | `src/app/src/subscriber/features/live-events/components/LivePlayer.tsx`, `src/app/package.json` | standard |
| List and detail pages, transcript panel, route, nav item, Vitest | `src/app/src/subscriber/features/live-events/**` | standard |

## Verification

- `npm run typecheck && npm run lint && npm run check && npm test` in `src/app`.
- Anonymous hub connection is rejected.
- Local: with a Live event streaming, `http://localhost:40083/live-events/{id}` plays audio and shows
  the transcript; reload mid-event backfills; ended event replays until `ReplayUntil`.
