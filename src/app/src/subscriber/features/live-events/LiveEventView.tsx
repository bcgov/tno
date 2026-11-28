import React from 'react';
import { FaArrowLeft, FaBroadcastTower } from 'react-icons/fa';
import { useNavigate, useParams } from 'react-router';

import {
  ILiveEventModel,
  ILiveKeywordAlertModel,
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

import { KeywordGroups, LiveEventStatus, LivePlayer, LiveTranscript } from './components';
import { useLiveTranscript } from './hooks';
import * as styled from './styled';

/** A live event: its audio, its transcript as it is spoken, and the user's keyword groups. */
export const LiveEventView: React.FC = () => {
  const { id } = useParams();
  const eventId = parseInt(id ?? '0');
  const api = useLiveEvents();
  const hub = useApiHub();
  const navigate = useNavigate();
  const [{ userInfo }] = useApp();
  const [{ impersonate }] = useProfileStore();
  const userId = impersonate?.id ?? userInfo?.id ?? 0;

  const [event, setEvent] = React.useState<ILiveEventModel>();
  const [missing, setMissing] = React.useState(false);
  const [failed, setFailed] = React.useState(false);
  const [groups, setGroups] = React.useState<ILiveKeywordGroupModel[]>([]);
  const [alerts, setAlerts] = React.useState<ILiveKeywordAlertModel[]>([]);
  const isLive = event?.status === LiveEventStatusName.Live;
  const { lines, interim } = useLiveTranscript(eventId, isLive);

  const load = React.useCallback(() => {
    if (!eventId) return;
    setMissing(false);
    setFailed(false);
    Promise.all([api.getLiveEvent(eventId), api.findKeywordGroups(), api.findAlerts(eventId)])
      .then(([e, g, a]) => {
        if (!e.data) setMissing(true);
        setEvent(e.data);
        setGroups(g.data);
        setAlerts(a.data);
      })
      // The error toast says why; the page offers a retry.
      .catch(() => setFailed(true));
  }, [api, eventId]);

  useLoadOnChange(eventId, load);

  const onEventUpdated = React.useCallback(
    (updated: ILiveEventModel) => {
      if (updated.id === eventId) setEvent(updated);
    },
    [eventId],
  );
  const onAlert = React.useCallback(
    (alert: ILiveKeywordAlertModel) => {
      if (alert.liveEventId === eventId)
        setAlerts((current) =>
          current.some((a) => a.id === alert.id) ? current : [...current, alert],
        );
    },
    [eventId],
  );
  hub.useHubEffect(MessageTargetKey.LiveEventUpdated, onEventUpdated);
  hub.useHubEffect(MessageTargetKey.LiveKeywordAlert, onAlert);

  const keywords = React.useMemo(
    () => groups.filter((g) => g.isEnabled).flatMap((g) => g.keywords),
    [groups],
  );
  const canPlay =
    event?.status === LiveEventStatusName.Live || event?.status === LiveEventStatusName.Ended;

  return (
    <styled.LiveEvents>
      <PageSection
        header={
          <>
            <FaBroadcastTower className="page-icon" /> {event?.name ?? 'Live Event'}
          </>
        }
      >
        <div className="back">
          <Button variant="link" onClick={() => navigate('/live-events')}>
            <FaArrowLeft /> All live events
          </Button>
        </div>
        <Loader visible={!event && !missing && !failed} />
        {missing && <div className="empty">This live event does not exist.</div>}
        {failed && !event && (
          <div className="empty">
            The live event could not be loaded.{' '}
            <Button variant="link" onClick={load}>
              Try again
            </Button>
          </div>
        )}
        {event && (
          <div className="live-events-layout">
            <div className="event-detail">
              <div className="event-heading">
                <LiveEventStatus event={event} />
                {event.description && <div className="event-description">{event.description}</div>}
              </div>
              {canPlay ? (
                <LivePlayer eventId={event.id} live={isLive} />
              ) : (
                <div className="empty">The audio starts when the event goes live.</div>
              )}
              {!!alerts.length && (
                <div className="alerts" role="status">
                  {alerts.map((a) => (
                    <div key={a.id} className="alert">
                      <strong>{a.liveKeywordGroupName}</strong> matched “{a.keyword}”
                    </div>
                  ))}
                </div>
              )}
              <LiveTranscript lines={lines} interim={interim} keywords={keywords} live={isLive} />
            </div>
            <aside>
              <KeywordGroups
                userId={userId}
                groups={groups}
                onChange={setGroups}
                alertedGroupIds={alerts.map((a) => a.liveKeywordGroupId)}
              />
            </aside>
          </div>
        )}
      </PageSection>
    </styled.LiveEvents>
  );
};
