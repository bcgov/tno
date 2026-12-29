import { describe, expect, it } from 'vitest';

import {
  parseContentId,
  toItemText,
  toRequestState,
} from '../../../features/transcription-request/utils';

describe('toRequestState', () => {
  it.each([
    [200, 'received'],
    [208, 'received'],
    [400, 'unavailable'],
    [401, 'sessionEnded'],
    [403, 'notAllowed'],
    [404, 'notFound'],
    [204, 'failed'],
    [500, 'failed'],
    [503, 'failed'],
    [undefined, 'failed'],
  ])('maps %s to %s', (status, expected) => {
    expect(toRequestState(status)).toBe(expected);
  });
});

describe('parseContentId', () => {
  it.each([
    ['5', 5],
    ['123456', 123456],
    [undefined, undefined],
    ['', undefined],
    ['0', undefined],
    ['-1', undefined],
    ['1.5', undefined],
    ['05', undefined],
    ['1e3', undefined],
    ['abc', undefined],
    ['99999999999999999999', undefined],
  ])('reads %s as %s', (value, expected) => {
    expect(parseContentId(value)).toBe(expected);
  });
});

describe('toItemText', () => {
  it('trims the value', () => {
    expect(toItemText('  Headline  ', 10)).toBe('Headline');
  });

  it('returns undefined for an empty value', () => {
    expect(toItemText(null, 10)).toBeUndefined();
    expect(toItemText('   ', 10)).toBeUndefined();
  });

  it('cuts a long value with an ellipsis', () => {
    expect(toItemText('abcdefghijkl', 10)).toBe('abcdefghij…');
    expect(toItemText('abcdefghij', 10)).toBe('abcdefghij');
  });
});
