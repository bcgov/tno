import { AxiosResponse } from 'axios';
import React from 'react';

import {
  ILiveEventModel,
  ILiveKeywordAlertModel,
  ILiveKeywordGroupModel,
  ILiveKeywordSubscriberModel,
  ILiveTranscriptModel,
  useApi,
} from '..';
import { defaultEnvelope, ILifecycleToasts } from '../../summon';

/**
 * Requests to the API for Live Events and the user's live keyword groups.
 * @returns The Live Events API requests.
 */
export const useApiSubscriberLiveEvents = (
  options: {
    lifecycleToasts?: ILifecycleToasts;
    selector?: Function;
    envelope?: typeof defaultEnvelope;
    baseURL?: string;
  } = {},
) => {
  const api = useApi(options);

  return React.useRef({
    findLiveEvents: () => {
      return api.get<never, AxiosResponse<ILiveEventModel[]>, any>(`/subscriber/live-events`);
    },
    getLiveEvent: (id: number) => {
      return api.get<never, AxiosResponse<ILiveEventModel>, any>(`/subscriber/live-events/${id}`);
    },
    findTranscripts: (id: number, afterSequence?: number) => {
      const query = afterSequence !== undefined ? `?afterSequence=${afterSequence}` : '';
      return api.get<never, AxiosResponse<ILiveTranscriptModel[]>, any>(
        `/subscriber/live-events/${id}/transcripts${query}`,
      );
    },
    findAlerts: (id: number) => {
      return api.get<never, AxiosResponse<ILiveKeywordAlertModel[]>, any>(
        `/subscriber/live-events/${id}/alerts`,
      );
    },
    findKeywordGroups: () => {
      return api.get<never, AxiosResponse<ILiveKeywordGroupModel[]>, any>(
        `/subscriber/live-keyword-groups`,
      );
    },
    addKeywordGroup: (model: ILiveKeywordGroupModel) => {
      return api.post<ILiveKeywordGroupModel, AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/subscriber/live-keyword-groups`,
        model,
      );
    },
    updateKeywordGroup: (model: ILiveKeywordGroupModel) => {
      return api.put<ILiveKeywordGroupModel, AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/subscriber/live-keyword-groups/${model.id}`,
        model,
      );
    },
    deleteKeywordGroup: (model: ILiveKeywordGroupModel) => {
      return api.delete<ILiveKeywordGroupModel, AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/subscriber/live-keyword-groups/${model.id}`,
      );
    },
    updateKeywordGroupSubscribers: (id: number, subscribers: ILiveKeywordSubscriberModel[]) => {
      return api.put<ILiveKeywordSubscriberModel[], AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/subscriber/live-keyword-groups/${id}/subscribers`,
        subscribers,
      );
    },
    searchUsers: (keyword: string) => {
      return api.get<never, AxiosResponse<ILiveKeywordSubscriberModel[]>, any>(
        `/subscriber/live-keyword-groups/users?keyword=${encodeURIComponent(keyword)}`,
      );
    },
    unsubscribeKeywordGroup: (id: number) => {
      return api.put<never, AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/subscriber/live-keyword-groups/${id}/unsubscribe`,
      );
    },
  }).current;
};
