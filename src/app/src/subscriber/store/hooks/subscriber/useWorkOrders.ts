import { AxiosResponse } from 'axios';
import React from 'react';

import {
  IContentModel,
  IPaged,
  IWorkOrderFilter,
  IWorkOrderModel,
  useApiSubscriberWorkOrders,
} from '@/shared';

import { useAjaxWrapper } from '..';

interface IWorkOrderController {
  findWorkOrders: (filter: IWorkOrderFilter) => Promise<IPaged<IWorkOrderModel>>;
  transcribe: (content: IContentModel) => Promise<AxiosResponse<IWorkOrderModel>>;
  requestTranscript: (contentId: number) => Promise<AxiosResponse<IWorkOrderModel>>;
}

export const useWorkOrders = (): [any, IWorkOrderController] => {
  const dispatch = useAjaxWrapper();
  const api = useApiSubscriberWorkOrders();

  const controller = React.useMemo(
    () => ({
      findWorkOrders: async (filter: IWorkOrderFilter) => {
        const response = await dispatch<IPaged<IWorkOrderModel>>('find-work-orders', () =>
          api.findWorkOrders(filter),
        );
        return response.data as IPaged<IWorkOrderModel>;
      },
      transcribe: async (content: IContentModel) => {
        return (await dispatch('transcribe-content', () =>
          api.transcribe(content),
        )) as AxiosResponse<IWorkOrderModel>;
      },
      requestTranscript: async (contentId: number) => {
        // The page shows the outcome itself, so errors are thrown without the global error message.
        return await dispatch<IWorkOrderModel>(
          'request-transcript',
          () => api.requestTranscript(contentId),
          undefined,
          false,
          true,
        );
      },
    }),
    [api, dispatch],
  );

  return [{}, controller];
};
