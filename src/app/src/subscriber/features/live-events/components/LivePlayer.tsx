import Hls from 'hls.js';
import React from 'react';

import { Settings, useKeycloakWrapper } from '@/shared';

export interface ILivePlayerProps {
  /** The live event. */
  eventId: number;
  /** Play the live stream, otherwise the replay of the whole event. */
  live: boolean;
}

/**
 * Plays a live event's audio (HLS). Every playlist and segment request carries the user's token.
 */
export const LivePlayer: React.FC<ILivePlayerProps> = ({ eventId, live }) => {
  const keycloak = useKeycloakWrapper();
  const audio = React.useRef<HTMLAudioElement>(null);
  const [error, setError] = React.useState<string>();
  const token = React.useRef<string | undefined>(keycloak.instance.token);
  token.current = keycloak.instance.token;

  React.useEffect(() => {
    const element = audio.current;
    if (!element) return;
    setError(undefined);
    const url = `${Settings.ApiPath}/subscriber/live-events/${eventId}/stream/${live ? 'live' : 'replay'}.m3u8`;

    if (!Hls.isSupported()) {
      setError('This browser cannot play live audio.');
      return;
    }
    const hls = new Hls({
      xhrSetup: (xhr) => {
        if (token.current) xhr.setRequestHeader('Authorization', `Bearer ${token.current}`);
      },
      // Start near the live edge; the audio is a few seconds behind real time.
      liveSyncDurationCount: 2,
      manifestLoadingMaxRetry: 6,
      levelLoadingMaxRetry: 6,
    });
    hls.on(Hls.Events.ERROR, (_, data) => {
      if (!data.fatal) return;
      if (data.type === Hls.ErrorTypes.NETWORK_ERROR) {
        setError(
          live ? 'Waiting for the live audio…' : 'The recording is not available for replay.',
        );
        setTimeout(() => hls.startLoad(), 5000);
      } else if (data.type === Hls.ErrorTypes.MEDIA_ERROR) hls.recoverMediaError();
      else setError('The audio cannot be played.');
    });
    hls.on(Hls.Events.MANIFEST_PARSED, () => setError(undefined));
    hls.loadSource(url);
    hls.attachMedia(element);
    return () => hls.destroy();
  }, [eventId, live]);

  return (
    <div className="live-player">
      <audio ref={audio} controls preload="none" aria-label={live ? 'Live audio' : 'Recording'} />
      {error && <div className="player-status">{error}</div>}
    </div>
  );
};
