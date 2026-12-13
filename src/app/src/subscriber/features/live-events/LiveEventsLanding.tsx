import React from 'react';
import { FaBroadcastTower } from 'react-icons/fa';
import { useNavigate } from 'react-router';

import {
  ILiveEventModel,
  ILiveKeywordGroupModel,
  LiveEventStatusName,
  Loader,
  MessageTargetKey,
  useLoadOnChange,
} from '@/shared';
import { Button } from '@/subscriber/components/button';
import { PageSection } from '@/subscriber/components/section';
import { useApiHub, useApp, useLiveEvents } from '@/subscriber/store/hooks';
import { useProfileStore } from '@/subscriber/store/slices';

import { KeywordGroups, LiveEventStatus } from './components';
import * as styled from './styled';

/** The Live Events page: what is live now, what is coming up, recordings, and the user's keyword groups. */
export const LiveEventsLanding: React.FC = () => {
  const api = useLiveEvents();
  const hub = useApiHub();
  const navigate = useNavigate();
  const [{ userInfo }] = useApp();
  const [{ impersonate }] = useProfileStore();
  const [events, setEvents] = React.useState<ILiveEventModel[]>();
  const [groups, setGroups] = React.useState<ILiveKeywordGroupModel[]>([]);
  const [failed, setFailed] = React.useState(false);
  const userId = impersonate?.id ?? userInfo?.id ?? 0;

  const load = React.useCallback(async () => {
    setFailed(false);
    try {
      const [eventsResponse, groupsResponse] = await Promise.all([
        api.findLiveEvents(),
        api.findKeywordGroups(),
      ]);
      setEvents(eventsResponse.data);
      setGroups(groupsResponse.data);
    } catch {
      // The error toast says why; the page offers a retry.
      setFailed(true);
    }
  }, [api]);

  useLoadOnChange('live-events', load);

  const onEventUpdated = React.useCallback(() => {
    // A refresh from the hub; a failure is reported by the request log, the list is kept.
    api
      .findLiveEvents(true)
      .then((response) => setEvents(response.data))
      .catch(() => {});
  }, [api]);
  hub.useHubEffect(MessageTargetKey.LiveEventUpdated, onEventUpdated);

  const live = events?.filter((e) => e.status === LiveEventStatusName.Live) ?? [];
  const upcoming = events?.filter((e) => e.status === LiveEventStatusName.Scheduled) ?? [];
  const recent = events?.filter((e) => e.status === LiveEventStatusName.Ended) ?? [];

  const renderEvents = (items: ILiveEventModel[], empty: string) =>
    items.length ? (
      items.map((e) => (
        <button
          key={e.id}
          type="button"
          className={`event-card ${e.status.toLowerCase()}`}
          onClick={() => navigate(`/live-events/${e.id}`)}
        >
          <div className="event-name">{e.name}</div>
          <LiveEventStatus event={e} />
          {e.description && <div className="event-description">{e.description}</div>}
        </button>
      ))
    ) : (
      <div className="empty">{empty}</div>
    );

  return (
    <styled.LiveEvents>
      <PageSection
        header={
          <>
            <FaBroadcastTower className="page-icon" /> Live Events
          </>
        }
      >
        <div className="live-events-layout">
          <div className="events">
            <Loader visible={events === undefined && !failed} />
            {failed && (
              <div className="empty">
                Live events could not be loaded.{' '}
                <Button variant="link" onClick={() => load()}>
                  Try again
                </Button>
              </div>
            )}
            {events && (
              <>
                <h2>Live now</h2>
                {renderEvents(live, 'Nothing is live right now.')}
                <h2>Upcoming</h2>
                {renderEvents(upcoming, 'No events are scheduled.')}
                <h2>Recordings</h2>
                {renderEvents(recent, 'No recent events.')}
              </>
            )}
          </div>
          <aside>
            <KeywordGroups userId={userId} groups={groups} onChange={setGroups} />
          </aside>
        </div>
      </PageSection>
    </styled.LiveEvents>
  );
};
