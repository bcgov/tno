import React from 'react';

import {
  ILiveKeywordGroupModel,
  ILiveKeywordSubscriberModel,
  useApiSubscriberLiveEvents,
} from '@/shared';
import { useAjaxWrapper } from '@/subscriber/store/hooks';

/**
 * The live event requests, made through the app's request log so a failure shows the standard
 * error toast. Background requests (hub refreshes, transcript catch-up) are silent: they do not
 * show the loading indicator, but their failures are still reported.
 * @returns The live event requests.
 */
export const useLiveEvents = () => {
  const api = useApiSubscriberLiveEvents();
  const dispatch = useAjaxWrapper();

  return React.useMemo(
    () => ({
      findLiveEvents: (silent = false) =>
        dispatch('live-events-find', () => api.findLiveEvents(), undefined, silent),
      getLiveEvent: (id: number) => dispatch('live-event-get', () => api.getLiveEvent(id)),
      findTranscripts: (id: number, afterSequence?: number) =>
        dispatch(
          'live-event-transcripts',
          () => api.findTranscripts(id, afterSequence),
          undefined,
          true,
        ),
      findAlerts: (id: number) => dispatch('live-event-alerts', () => api.findAlerts(id)),
      findKeywordGroups: () => dispatch('live-keyword-groups-find', () => api.findKeywordGroups()),
      addKeywordGroup: (model: ILiveKeywordGroupModel) =>
        dispatch('live-keyword-group-add', () => api.addKeywordGroup(model)),
      updateKeywordGroup: (model: ILiveKeywordGroupModel) =>
        dispatch('live-keyword-group-update', () => api.updateKeywordGroup(model)),
      deleteKeywordGroup: (model: ILiveKeywordGroupModel) =>
        dispatch('live-keyword-group-delete', () => api.deleteKeywordGroup(model)),
      updateKeywordGroupSubscribers: (id: number, subscribers: ILiveKeywordSubscriberModel[]) =>
        dispatch('live-keyword-group-subscribers', () =>
          api.updateKeywordGroupSubscribers(id, subscribers),
        ),
      searchUsers: (keyword: string) =>
        dispatch('live-keyword-users', () => api.searchUsers(keyword), undefined, true),
      unsubscribeKeywordGroup: (id: number) =>
        dispatch('live-keyword-group-unsubscribe', () => api.unsubscribeKeywordGroup(id)),
    }),
    [api, dispatch],
  );
};
