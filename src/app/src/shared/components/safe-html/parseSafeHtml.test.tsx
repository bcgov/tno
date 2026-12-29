import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import { parseSafeHtml } from './parseSafeHtml';
import {
  chartUnavailableNotice,
  reportTemplateOutput,
  unsupportedMarkup,
} from './safeHtmlFixtures';

const renderParsed = (node: ReturnType<typeof parseSafeHtml>) =>
  render(<div>{node}</div>).container.firstElementChild!;

describe('parseSafeHtml', () => {
  it('returns text unchanged', () => {
    expect(parseSafeHtml('Plain text')).toBe('Plain text');
  });

  it.each([undefined, null, ''])('returns no elements for %s', (html) => {
    expect(renderParsed(parseSafeHtml(html)).innerHTML).toBe('');
  });

  it('keeps search highlighting', () => {
    const root = renderParsed(parseSafeHtml('The <mark>budget</mark> was <b>tabled</b>'));
    expect(root.querySelector('mark')!.textContent).toBe('budget');
    expect(root.querySelector('b')!.textContent).toBe('tabled');
  });

  it('uses the article profile by default', () => {
    const root = renderParsed(parseSafeHtml(reportTemplateOutput));
    expect(root.querySelector('style')).toBeNull();
    expect(root.querySelector('#top')).not.toBeNull();
  });

  it.each(['article', 'document'] as const)(
    'removes unsupported elements and attributes in the %s profile',
    (profile) => {
      const root = renderParsed(parseSafeHtml(unsupportedMarkup, profile));
      expect(
        root.querySelectorAll(
          'script, iframe, object, embed, form, input, button, select, textarea',
        ),
      ).toHaveLength(0);
      expect(root.querySelectorAll('[onclick], [onerror]')).toHaveLength(0);
      expect(root.querySelector('#script-link')!.hasAttribute('href')).toBe(false);
      expect(root.querySelector('#kept')!.textContent).toBe('Kept text');
    },
  );

  it('keeps style rules, ids and in-page anchors in the document profile', () => {
    const root = renderParsed(parseSafeHtml(reportTemplateOutput, 'document'));
    expect(root.querySelector('style')!.textContent).toContain('overflow-wrap: break-word;');
    expect(root.querySelector('#item-12-345')).not.toBeNull();
    expect(root.querySelector('a[href="#item-12-345"]')).not.toBeNull();
    const external = root.querySelector('a[target="_blank"]')!;
    expect(external.getAttribute('rel')).toBe('noopener noreferrer');
  });

  it('keeps the chart unavailable notice in the document profile', () => {
    const root = renderParsed(parseSafeHtml(chartUnavailableNotice, 'document'));
    const table = root.querySelector('table.chart-unavailable')!;
    expect(table.getAttribute('role')).toBe('presentation');
    expect(table.getAttribute('cellpadding')).toBe('0');
    expect(table.querySelector('td')!.getAttribute('bgcolor')).toBe('#F5F5F5');
    expect(table.querySelector('strong')!.textContent).toBe('Chart unavailable');
    expect(table.textContent).toContain(
      'This chart could not be included in this report. The rest of the report is not affected.',
    );
  });
});
