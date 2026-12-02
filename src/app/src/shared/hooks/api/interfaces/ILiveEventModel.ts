import { LiveEventStatusName } from '../constants';
import { IAuditColumnsModel } from './IAuditColumnsModel';

/** One occurrence of a live audio broadcast. */
export interface ILiveEventModel extends IAuditColumnsModel {
  id: number;
  name: string;
  description: string;
  isEnabled: boolean;
  sortOrder: number;
  liveSourceId: number;
  liveSourceName?: string;
  language?: string;
  status: LiveEventStatusName;
  scheduledStartOn?: string;
  scheduledEndOn?: string;
  startedOn?: string;
  endedOn?: string;
  endReason?: string;
  sourceId?: number;
  sourceName?: string;
  sourceCode?: string;
  mediaTypeId?: number;
  mediaTypeName?: string;
  licenseId?: number;
  licenseName?: string;
  /** The content created from the recording once the event ended. */
  /** Whether the recording and transcript are saved as content when the event ends. */
  saveAsContent: boolean;
  contentId?: number;
  /** The event can be replayed until this time. */
  replayUntil?: string;
}
