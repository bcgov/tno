import { useFormikContext } from 'formik';
import React from 'react';

import { useApiHub, useLiveEvents } from '@/editor/store/hooks';
import { ILiveEventModel, LiveEventStatusName, Row, useLiveTranscript } from '@/shared';
import { dayjs } from '@/shared/utils/date';

/** How close to the bottom (px) still counts as following the newest line. */
const followThreshold = 40;

/**
 * The event's transcript. While the event is live, new lines arrive over SignalR and the list
 * scrolls to them, unless the editor has scrolled up to read earlier lines.
 */
export const LiveEventTranscript: React.FC = () => {
  const { values } = useFormikContext<ILiveEventModel>();
  const api = useLiveEvents();
  const hub = useApiHub();
  const live = values.status === LiveEventStatusName.Live;
  const { lines, interim } = useLiveTranscript(values.id, live, hub, api.findTranscripts);
  const container = React.useRef<HTMLDivElement>(null);
  const [follow, setFollow] = React.useState(true);

  React.useEffect(() => {
    if (follow && container.current) container.current.scrollTop = container.current.scrollHeight;
  }, [follow, lines, interim]);

  return (
    <>
      <Row justifyContent="space-between" alignItems="center">
        <span>
          {lines.length ? `${lines.length} lines` : 'There is no transcript for this event yet.'}
        </span>
        {live && (
          <span className="following">
            {follow ? (
              'Following live'
            ) : (
              <button type="button" className="return-to-live" onClick={() => setFollow(true)}>
                Return to live
              </button>
            )}
          </span>
        )}
      </Row>
      {(!!lines.length || !!interim) && (
        <div
          className="transcript"
          ref={container}
          role="log"
          aria-label="Event transcript"
          aria-live={live ? 'polite' : undefined}
          tabIndex={0}
          onScroll={(e) => {
            const el = e.currentTarget;
            setFollow(el.scrollHeight - el.scrollTop - el.clientHeight < followThreshold);
          }}
        >
          {lines.map((t) => (
            <div key={t.sequence} className="line">
              <span className="time">{dayjs(t.startedOn).format('h:mm:ss a')}</span>
              {t.text}
            </div>
          ))}
          {interim && (
            <div className="line interim">
              <span className="time">Listening</span>
              {interim.text}
            </div>
          )}
        </div>
      )}
    </>
  );
};
