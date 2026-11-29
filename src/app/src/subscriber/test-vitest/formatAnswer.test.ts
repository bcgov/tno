import { describe, expect, it } from 'vitest';

import { formatAnswer } from '@/subscriber/features/ai-analysis/utils';

describe('formatAnswer', () => {
  it('opens story links in a new tab', () => {
    const html = formatAnswer('<p><a href="/view/9299092">Eby has only himself to blame</a></p>');
    const link = new DOMParser().parseFromString(html, 'text/html').querySelector('a');
    expect(link?.getAttribute('href')).toBe('/view/9299092');
    expect(link?.getAttribute('target')).toBe('_blank');
    expect(link?.getAttribute('rel')).toBe('noopener noreferrer');
  });

  it('removes script', () => {
    const html = formatAnswer(
      '<p onclick="alert(1)">Hi</p><script>alert(2)</script><a href="javascript:alert(3)">x</a>',
    );
    expect(html).not.toMatch(/onclick|<script|javascript:/);
    expect(html).toContain('Hi');
  });

  it('returns empty for no answer', () => {
    expect(formatAnswer('')).toBe('');
    expect(formatAnswer(undefined)).toBe('');
  });
});
