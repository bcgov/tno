import { ILiveEventModel, LiveEventStatusName } from '@/shared';

/** A new live event. */
export const defaultLiveEvent: ILiveEventModel = {
  id: 0,
  name: '',
  description: '',
  isEnabled: true,
  sortOrder: 0,
  liveSourceId: 0,
  status: LiveEventStatusName.Scheduled,
  saveAsContent: true,
};
