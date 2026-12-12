export enum MessageTarget {
  /** Content messages */
  ContentAdded = 0,
  /** Content messages */
  ContentUpdated = 1,
  /** Content messages */
  ContentDeleted = 2,
  /** Work order messages */
  WorkOrder = 3,
  /** Content action message */
  ContentActionUpdated = 4,
  /** Ingest updated */
  IngestUpdated = 5,
  /** Ingest deleted */
  IngestDeleted = 6,
  /** Report status updated */
  ReportStatus = 7,
  /** Request for the user to be logged out automatically */
  Logout = 8,
  /** A system message. */
  SystemMessage = 9,
  /** Automation run updated */
  AutomationRunUpdated = 10,
  /** A live event was started, stopped or changed */
  LiveEventUpdated = 11,
  /** A final line of a live event's transcript */
  LiveTranscript = 12,
  /** The partial text of the live transcript line being recognized */
  LiveTranscriptInterim = 13,
  /** A live keyword group matched during a live event */
  LiveKeywordAlert = 14,
}
