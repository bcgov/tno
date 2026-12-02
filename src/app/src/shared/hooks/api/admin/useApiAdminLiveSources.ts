import { AxiosResponse } from 'axios';
import React from 'react';

import { ILiveSourceKeyModel, ILiveSourceModel, useApi } from '..';
import { defaultEnvelope, ILifecycleToasts } from '../../summon';

/**
 * Requests to the API for administrators to manage the capture devices that stream live audio.
 * @returns The live source API requests.
 */
export const useApiAdminLiveSources = (
  options: {
    lifecycleToasts?: ILifecycleToasts;
    selector?: Function;
    envelope?: typeof defaultEnvelope;
    baseURL?: string;
  } = {},
) => {
  const api = useApi(options);

  return React.useRef({
    findLiveSources: () => {
      return api.get<never, AxiosResponse<ILiveSourceModel[]>, any>(`/admin/live-sources`);
    },
    getLiveSource: (id: number) => {
      return api.get<never, AxiosResponse<ILiveSourceModel>, any>(`/admin/live-sources/${id}`);
    },
    addLiveSource: (model: ILiveSourceModel) => {
      return api.post<ILiveSourceModel, AxiosResponse<ILiveSourceKeyModel>, any>(
        `/admin/live-sources`,
        model,
      );
    },
    updateLiveSource: (model: ILiveSourceModel) => {
      return api.put<ILiveSourceModel, AxiosResponse<ILiveSourceModel>, any>(
        `/admin/live-sources/${model.id}`,
        model,
      );
    },
    rotateKey: (id: number) => {
      return api.post<never, AxiosResponse<ILiveSourceKeyModel>, any>(
        `/admin/live-sources/${id}/key`,
      );
    },
    deleteLiveSource: (model: ILiveSourceModel) => {
      return api.delete<ILiveSourceModel, AxiosResponse<ILiveSourceModel>, any>(
        `/admin/live-sources/${model.id}`,
      );
    },
  }).current;
};
