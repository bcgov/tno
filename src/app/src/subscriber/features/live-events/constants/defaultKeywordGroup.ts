import { defaultKeywordColor, ILiveKeywordGroupModel } from '@/shared';

/** A new keyword group. */
export const defaultKeywordGroup: ILiveKeywordGroupModel = {
  id: 0,
  name: '',
  description: '',
  isEnabled: true,
  sortOrder: 0,
  ownerId: 0,
  keywords: [''],
  color: defaultKeywordColor,
  notificationId: 0,
  subscribers: [],
};
