import { INotificationModel } from './INotificationModel';

/** Preview or send a test of a live keyword group's notification, for a past alert or sample data. */
export interface ILiveNotificationTestModel {
  /** The notification with its unsaved changes, for a preview. A test email uses the saved one. */
  notification?: INotificationModel;
  /** One of the group's past alerts; when not set the sample data is used. */
  liveKeywordAlertId?: number;
  eventName: string;
  keyword: string;
  excerpt: string;
}
