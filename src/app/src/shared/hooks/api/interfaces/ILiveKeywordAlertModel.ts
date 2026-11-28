import { LiveEventStatusName } from '../constants';

/** The first match of a keyword group during a live event. */
export interface ILiveKeywordAlertModel {
  id: number;
  liveKeywordGroupId: number;
  liveKeywordGroupName: string;
  notificationId: number;
  liveEventId: number;
  liveEventName: string;
  liveEventStatus: LiveEventStatusName;
  liveEventEndedOn?: string;
  liveTranscriptId: number;
  keyword: string;
  excerpt: string;
  createdOn: string;
}
