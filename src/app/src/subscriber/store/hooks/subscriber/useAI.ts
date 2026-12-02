import React from 'react';

import { useAjaxWrapper } from '@/subscriber/store/hooks';

import { IAIRequestModel, IAIResponseModel, useApiSubscriberAI } from './useApiSubscriberAI';

export type { IAIRequestModel, IAIResponseModel } from './useApiSubscriberAI';

interface IAIController {
  analyze: (request: IAIRequestModel) => Promise<IAIResponseModel>;
}

export const useAI = (): IAIController => {
  const api = useApiSubscriberAI();
  const dispatch = useAjaxWrapper();

  return React.useMemo(
    () => ({
      analyze: async (request: IAIRequestModel) => {
        const response = await dispatch<IAIResponseModel>('ai-analyze', () => api.analyze(request));
        return response.data;
      },
    }),
    [api, dispatch],
  );
};
