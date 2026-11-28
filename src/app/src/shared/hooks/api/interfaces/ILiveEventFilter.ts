import { LiveEventStatusName } from '../constants';

/** The query editors use to find live events (server-side paging). */
export interface ILiveEventFilter {
  /** Part of the event name, case-insensitive. */
  name?: string;
  status?: LiveEventStatusName[];
  liveSourceId?: number;
  /** The page number, starting at 1. */
  page?: number;
  quantity?: number;
  /** e.g. `name desc` */
  sort?: string[];
}
