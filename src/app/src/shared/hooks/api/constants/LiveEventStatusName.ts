/** The lifecycle states of a live event, as the API serializes them. */
export enum LiveEventStatusName {
  /** Defined, and optionally scheduled, but not started. */
  Scheduled = 'Scheduled',
  /** Started; audio is streamed, transcribed and matched against keywords. */
  Live = 'Live',
  /** Stopped. */
  Ended = 'Ended',
  /** Will not take place. */
  Cancelled = 'Cancelled',
}
