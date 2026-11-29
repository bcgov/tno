import { IAuditColumnsModel } from './IAuditColumnsModel';
import { ILiveKeywordSubscriberModel } from './ILiveKeywordSubscriberModel';

/** A user's keywords, matched against live event transcripts. */
export interface ILiveKeywordGroupModel extends IAuditColumnsModel {
  id: number;
  name: string;
  description: string;
  isEnabled: boolean;
  sortOrder: number;
  ownerId: number;
  ownerName?: string;
  ownerEmail?: string;
  /** Words and phrases; any one of them matching triggers the group. */
  keywords: string[];
  /** The '#rrggbb' color the group's keywords are highlighted with in transcripts. */
  color: string;
  notificationId: number;
  subscribers: ILiveKeywordSubscriberModel[];
}
