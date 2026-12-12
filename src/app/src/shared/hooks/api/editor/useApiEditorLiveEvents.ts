import { AxiosResponse } from 'axios';
import React from 'react';

import {
  ILiveEventFilter,
  ILiveEventModel,
  ILiveKeywordGroupModel,
  ILiveKeywordSubscriberModel,
  ILiveSourceModel,
  ILiveTranscriptModel,
  IPaged,
  useApi,
} from '..';
import { toQueryString } from '../../../utils';
import { defaultEnvelope, ILifecycleToasts } from '../../summon';

/**
 * Requests to the API for editors to schedule, start and stop live events.
 * @returns The live event API requests.
 */
export const useApiEditorLiveEvents = (
  options: {
    lifecycleToasts?: ILifecycleToasts;
    selector?: Function;
    envelope?: typeof defaultEnvelope;
    baseURL?: string;
  } = {},
) => {
  const api = useApi(options);

  return React.useRef({
    findLiveEvents: (filter: ILiveEventFilter = {}) => {
      return api.get<never, AxiosResponse<IPaged<ILiveEventModel>>, any>(
        `/editor/live-events?${toQueryString(filter)}`,
      );
    },
    findLiveSources: () => {
      return api.get<never, AxiosResponse<ILiveSourceModel[]>, any>(`/editor/live-events/sources`);
    },
    getLiveEvent: (id: number) => {
      return api.get<never, AxiosResponse<ILiveEventModel>, any>(`/editor/live-events/${id}`);
    },
    addLiveEvent: (model: ILiveEventModel) => {
      return api.post<ILiveEventModel, AxiosResponse<ILiveEventModel>, any>(
        `/editor/live-events`,
        model,
      );
    },
    updateLiveEvent: (model: ILiveEventModel) => {
      return api.put<ILiveEventModel, AxiosResponse<ILiveEventModel>, any>(
        `/editor/live-events/${model.id}`,
        model,
      );
    },
    deleteLiveEvent: (model: ILiveEventModel) => {
      return api.delete<ILiveEventModel, AxiosResponse<ILiveEventModel>, any>(
        `/editor/live-events/${model.id}`,
      );
    },
    startLiveEvent: (id: number) => {
      return api.put<never, AxiosResponse<ILiveEventModel>, any>(`/editor/live-events/${id}/start`);
    },
    stopLiveEvent: (id: number) => {
      return api.put<never, AxiosResponse<ILiveEventModel>, any>(`/editor/live-events/${id}/stop`);
    },
    cancelLiveEvent: (id: number) => {
      return api.put<never, AxiosResponse<ILiveEventModel>, any>(
        `/editor/live-events/${id}/cancel`,
      );
    },
    findTranscripts: (id: number, afterSequence?: number) => {
      const query = afterSequence !== undefined ? `?afterSequence=${afterSequence}` : '';
      return api.get<never, AxiosResponse<ILiveTranscriptModel[]>, any>(
        `/editor/live-events/${id}/transcripts${query}`,
      );
    },
    findKeywordGroups: () => {
      return api.get<never, AxiosResponse<ILiveKeywordGroupModel[]>, any>(
        `/editor/live-keyword-groups`,
      );
    },
    updateKeywordGroup: (model: ILiveKeywordGroupModel) => {
      return api.put<ILiveKeywordGroupModel, AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/editor/live-keyword-groups/${model.id}`,
        model,
      );
    },
    deleteKeywordGroup: (model: ILiveKeywordGroupModel) => {
      return api.delete<ILiveKeywordGroupModel, AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/editor/live-keyword-groups/${model.id}`,
      );
    },
    searchUsers: (keyword: string) => {
      return api.get<never, AxiosResponse<ILiveKeywordSubscriberModel[]>, any>(
        `/editor/live-keyword-groups/users?keyword=${encodeURIComponent(keyword)}`,
      );
    },
    updateKeywordGroupSubscribers: (id: number, subscribers: ILiveKeywordSubscriberModel[]) => {
      return api.put<ILiveKeywordSubscriberModel[], AxiosResponse<ILiveKeywordGroupModel>, any>(
        `/editor/live-keyword-groups/${id}/subscribers`,
        subscribers,
      );
    },
  }).current;
};
