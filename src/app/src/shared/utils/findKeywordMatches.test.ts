import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

import { findFirstKeyword, findKeywordMatches } from './findKeywordMatches';

interface IVector {
  text: string;
  keywords: string[];
  match: string | null;
}

// Shared with the API's LiveKeywordMatcher tests, so the browser highlights what the server alerts on.
const vectors: IVector[] = JSON.parse(
  readFileSync(resolve(process.cwd(), '../libs/core/Live/keyword-match-vectors.json'), 'utf8'),
);

describe('findFirstKeyword', () => {
  it.each(vectors.map((v) => [v.text, v] as const))('matches the shared vector: %s', (_, v) => {
    expect(findFirstKeyword(v.text, v.keywords) ?? null).toBe(v.match);
  });
});

describe('findKeywordMatches', () => {
  it('returns the position of each match in the original text', () => {
    const text = 'Housing, and the carbon-tax: housing again.';
    const matches = findKeywordMatches(text, ['carbon tax', 'housing']);
    expect(matches.map((m) => text.slice(m.start, m.end))).toEqual([
      'Housing',
      'carbon-tax',
      'housing',
    ]);
  });

  it('matches accented text without accents', () => {
    const text = 'La ministre de la Santé';
    const [match] = findKeywordMatches(text, ['sante']);
    expect(text.slice(match.start, match.end)).toBe('Santé');
  });
});
