/** A user who receives a live keyword group's alerts. */
export interface ILiveKeywordSubscriberModel {
  userId: number;
  username?: string;
  displayName?: string;
  email?: string;
  isSubscribed: boolean;
}
