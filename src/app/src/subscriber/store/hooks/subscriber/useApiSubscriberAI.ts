import { AxiosResponse } from 'axios';
import React from 'react';

import { defaultEnvelope, ILifecycleToasts, useApi } from '@/shared';

export interface IAIRequestModel {
  /** The question to ask. */
  prompt: string;
  /** The response id of the previous answer, to ask a follow-up question. */
  previousResponseId?: string;
}

export interface IAIResponseModel {
  /** The answer, as HTML. */
  text: string;
  /** Send back as the previous response id to continue the conversation. */
  responseId: string;
}

export const useApiSubscriberAI = (
  options: {
    lifecycleToasts?: ILifecycleToasts;
    selector?: Function;
    envelope?: typeof defaultEnvelope;
    baseURL?: string;
  } = {},
) => {
  const api = useApi(options);

  return React.useRef({
    analyze: (request: IAIRequestModel) => {
      return api.post<IAIResponseModel, AxiosResponse<IAIResponseModel>, IAIRequestModel>(
        `/subscriber/ai/analyze`,
        request,
      );
    },
  }).current;
};
