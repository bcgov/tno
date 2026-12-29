import { AxiosHeaders, RawAxiosRequestHeaders } from 'axios';
import { describe, expect, it } from 'vitest';

import { applyAuthorization } from './applyAuthorization';

describe('applyAuthorization', () => {
  it('sets a bearer Authorization header when there is a token', () => {
    const headers: RawAxiosRequestHeaders = { Accept: 'application/json' };
    expect(applyAuthorization(headers, 'abc')).toBe(headers);
    expect(headers).toEqual({ Accept: 'application/json', Authorization: 'Bearer abc' });
  });

  it.each([undefined, null, ''])('sends no Authorization header for %s', (token) => {
    const headers: RawAxiosRequestHeaders = { Accept: 'application/json' };
    applyAuthorization(headers, token);
    expect(headers).toEqual({ Accept: 'application/json' });
  });

  it.each([undefined, null, ''])('removes an existing Authorization header for %s', (token) => {
    const headers: RawAxiosRequestHeaders = { Authorization: 'Bearer old' };
    applyAuthorization(headers, token);
    expect('Authorization' in headers).toBe(false);
  });

  it('sets and removes the header on the headers of an Axios request', () => {
    const headers = new AxiosHeaders({ Accept: 'application/json' });
    applyAuthorization(headers, 'abc');
    expect(headers.get('Authorization')).toBe('Bearer abc');

    applyAuthorization(headers, undefined);
    expect(headers.has('Authorization')).toBe(false);
    expect(headers.get('Accept')).toBe('application/json');
  });
});
