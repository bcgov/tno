import { useLiveTranscript as useSharedLiveTranscript } from '@/shared';
import { useApiHub, useLiveEvents } from '@/subscriber/store/hooks';

/**
 * The transcript of a live event, followed live over the subscriber's SignalR hub.
 * @param id The live event.
 * @param live Whether the event is live (follow it) or not (load once).
 * @returns The final lines, in order, and the line currently being recognized.
 */
export const useLiveTranscript = (id: number, live: boolean) => {
  const api = useLiveEvents();
  const hub = useApiHub();
  return useSharedLiveTranscript(id, live, hub, api.findTranscripts);
};
