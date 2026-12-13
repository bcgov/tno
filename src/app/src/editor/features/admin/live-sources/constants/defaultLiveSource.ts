import { ILiveSourceModel } from '@/shared';

/** A new live source. */
export const defaultLiveSource: ILiveSourceModel = {
  id: 0,
  name: '',
  description: '',
  isEnabled: true,
  sortOrder: 0,
  language: 'en-CA',
};
