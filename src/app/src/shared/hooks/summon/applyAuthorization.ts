import { AxiosHeaders, RawAxiosRequestHeaders } from 'axios';

/**
 * Sets the Authorization header of a request when there is a token, and removes it when there is
 * none, so a request without a session carries no Authorization header.
 * @param headers The request headers, changed in place.
 * @param token The access token, if there is a session.
 * @returns The same headers.
 */
export const applyAuthorization = <T extends RawAxiosRequestHeaders | AxiosHeaders>(
  headers: T,
  token?: string | null,
): T => {
  if (typeof token === 'string' && token.length > 0) {
    headers.Authorization = `Bearer ${token}`;
  } else if (headers instanceof AxiosHeaders) {
    headers.delete('Authorization');
  } else {
    delete headers.Authorization;
  }
  return headers;
};
