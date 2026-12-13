export enum MessageTargetKey {
  /** Content messages */
  ContentAdded = 'content-added',
  /** Content messages */
  ContentUpdated = 'content-updated',
  /** Content messages */
  ContentDeleted = 'content-deleted',
  /** Work order messages */
  WorkOrder = 'work-order',
  /** Content action message */
  ContentActionUpdated = 'content-action-updated',
  /** Ingest updated */
  IngestUpdated = 'ingest-updated',
  /** Ingest deleted */
  IngestDeleted = 'ingest-deleted',
  /** Report status updated */
  ReportStatus = 'report-status',
  /** Request for the user to be logged out automatically */
  Logout = 'logout',
  /** A system message. */
  SystemMessage = 'system-message',
  /** Automation run updated */
  AutomationRunUpdated = 'automation-run-updated',
  /** A live event was started, stopped or changed */
  LiveEventUpdated = 'live-event-updated',
  /** A final line of a live event's transcript */
  LiveTranscript = 'live-transcript',
  /** The partial text of the live transcript line being recognized */
  LiveTranscriptInterim = 'live-transcript-interim',
  /** A live keyword group matched during a live event */
  LiveKeywordAlert = 'live-keyword-alert',
}
