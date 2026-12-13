import {
  IFilterSettingsModel,
  ILiveKeywordGroupModel,
  INotificationInstanceModel,
  INotificationTemplateModel,
  ISortableModel,
  IUserModel,
  IUserNotificationModel,
} from '.';
import { NotificationTypeName, ResendOptionName } from '..';

export interface INotificationModel extends ISortableModel<number> {
  ownerId?: number;
  owner?: IUserModel;
  notificationType: NotificationTypeName;
  settings: IFilterSettingsModel;
  query: any;
  templateId: number;
  template?: INotificationTemplateModel;
  resend: ResendOptionName;
  isPublic: boolean;
  alertOnIndex: boolean;
  subscribers: IUserNotificationModel[];
  instances?: INotificationInstanceModel[];
  /** The live keyword group that owns this notification; saved with the notification. */
  liveKeywordGroup?: ILiveKeywordGroupModel;
}
