import { describe, expect, it } from 'vitest';

import { getLinkToken } from '../../../features/my-reports/utils/getLinkToken';

describe('getLinkToken', () => {
  it.each([
    ['#g=abc', 'abc'],
    ['g=abc', 'abc'],
    ['#x=1&g=a%2Bb', 'a+b'],
    ['#g=Zm9v-YmFy_', 'Zm9v-YmFy_'],
    ['', undefined],
    ['#', undefined],
    ['#g=', undefined],
    ['#x=abc', undefined],
  ])('reads %j as %j', (hash, token) => {
    expect(getLinkToken(hash)).toBe(token);
  });
});
