/** One line of a live event's transcript. */
export interface ILiveTranscriptModel {
  id: number;
  liveEventId: number;
  /** Order of the line within the event. */
  sequence: number;
  /** When the speech started. */
  startedOn: string;
  offsetMs: number;
  durationMs: number;
  text: string;
  confidence?: number;
  /** Partial text of the line still being recognized. */
  isInterim?: boolean;
}
