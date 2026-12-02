import React from 'react';

import { IKeywordColor, ILiveTranscriptModel } from '@/shared';
import { dayjs } from '@/shared/utils/date';

import { HighlightedText } from './HighlightedText';

export interface ILiveTranscriptProps {
  lines: ILiveTranscriptModel[];
  interim?: ILiveTranscriptModel;
  /** The keywords of the user's enabled groups, highlighted in the text in their group's color. */
  keywords: IKeywordColor[];
  live: boolean;
}

/**
 * The transcript of a live event. While live it follows the newest line unless the user scrolled up.
 */
export const LiveTranscript: React.FC<ILiveTranscriptProps> = ({
  lines,
  interim,
  keywords,
  live,
}) => {
  const container = React.useRef<HTMLDivElement>(null);
  const [follow, setFollow] = React.useState(true);

  React.useEffect(() => {
    if (live && follow && container.current)
      container.current.scrollTop = container.current.scrollHeight;
  }, [follow, interim, lines, live]);

  return (
    <div className="live-transcript">
      <div
        className="transcript-lines"
        ref={container}
        role="region"
        aria-label="Event transcript"
        aria-live={live ? 'polite' : undefined}
        aria-atomic={false}
        tabIndex={0}
        onScroll={(e) => {
          const el = e.currentTarget;
          setFollow(el.scrollHeight - el.scrollTop - el.clientHeight < 40);
        }}
      >
        {!lines.length && !interim && (
          <div className="transcript-empty">
            {live ? 'Waiting for the speakers…' : 'There is no transcript for this event.'}
          </div>
        )}

        {lines.map((line, index) => (
          <div
            key={line.sequence}
            className={`transcript-line${live && index === lines.length - 1 ? ' newest' : ''}`}
          >
            <span className="transcript-time">{dayjs(line.startedOn).format('h:mm:ss a')}</span>
            <span className="transcript-text">
              <HighlightedText text={line.text} keywords={keywords} />
            </span>
          </div>
        ))}

        {interim && (
          <div key={interim.sequence} className="transcript-line interim">
            <span className="transcript-time interim-state">
              <span>Listening</span>
              <span className="listening-dots" aria-hidden="true">
                <i />
                <i />
                <i />
              </span>
            </span>
            <span className="transcript-text">{interim.text}</span>
          </div>
        )}
      </div>

      {live && (
        <div className="transcript-actions">
          {follow && <span className="following-live">Following live</span>}
          {!follow && (
            <button
              className="return-to-live"
              type="button"
              aria-label="Return to live transcript"
              onClick={() => {
                setFollow(true);
                container.current?.focus({ preventScroll: true });
              }}
            >
              Return to live
            </button>
          )}
        </div>
      )}
    </div>
  );
};
