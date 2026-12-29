/** The states of the transcript request page, other than signed out. */
export type RequestState =
  | 'ready'
  | 'submitting'
  | 'received'
  | 'notAllowed'
  | 'notFound'
  | 'unavailable'
  | 'failed'
  | 'sessionEnded';

/**
 * Determine the page state from the HTTP status of a transcript request.
 * Only the status is used; the response body is not read.
 * @param status The HTTP status, or undefined when no response was received.
 * @returns The page state.
 */
export const toRequestState = (status?: number): RequestState => {
  switch (status) {
    case 200:
    case 208:
      return 'received';
    case 400:
      return 'unavailable';
    case 401:
      return 'sessionEnded';
    case 403:
      return 'notAllowed';
    case 404:
      return 'notFound';
    default:
      return 'failed';
  }
};
