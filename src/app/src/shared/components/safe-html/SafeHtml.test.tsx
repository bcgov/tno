import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import { sanitizeHtml, type SafeHtmlProfile } from '@/shared/utils/sanitizeHtml';

import { SafeHtml } from './SafeHtml';
import {
  chartUnavailableNotice,
  reportTemplateDocument,
  reportTemplateOutput,
  unsupportedMarkup,
} from './safeHtmlFixtures';

const profiles: SafeHtmlProfile[] = ['article', 'document'];

/** The HTML as the browser parses it, which is the form a cleaned string is serialized in. */
const parsed = (html: string) => {
  const template = document.createElement('template');
  template.innerHTML = html;
  return template.innerHTML;
};

describe('SafeHtml', () => {
  it('renders in a div by default, with the class name given', () => {
    const { container } = render(<SafeHtml html="<p>Text</p>" className="summary" />);
    const element = container.firstElementChild!;
    expect(element.tagName).toBe('DIV');
    expect(element.className).toBe('summary');
    expect(element.innerHTML).toBe('<p>Text</p>');
  });

  it('renders in the element given by as', () => {
    const { container } = render(<SafeHtml as="span" html="<b>Text</b>" />);
    expect(container.firstElementChild!.tagName).toBe('SPAN');
    expect(container.firstElementChild!.innerHTML).toBe('<b>Text</b>');
  });

  it.each([undefined, null, ''])('renders an empty element for %s', (html) => {
    const { container } = render(<SafeHtml html={html} />);
    expect(container.firstElementChild!.innerHTML).toBe('');
  });

  it('uses the article profile by default', () => {
    const { container } = render(<SafeHtml html={'<style>p { color: red; }</style><p>Text</p>'} />);
    expect(container.querySelector('style')).toBeNull();
    expect(container.querySelector('p')!.textContent).toBe('Text');
  });

  describe.each(profiles)('%s profile', (profile) => {
    it('removes unsupported elements and attributes and keeps the content around them', () => {
      const { container } = render(<SafeHtml html={unsupportedMarkup} profile={profile} />);
      const root = container.firstElementChild!;
      expect(
        root.querySelectorAll(
          'script, iframe, object, embed, form, input, button, select, textarea',
        ),
      ).toHaveLength(0);
      expect(root.querySelectorAll('[onclick], [onerror]')).toHaveLength(0);
      expect(root.querySelector('#script-link')!.hasAttribute('href')).toBe(false);
      expect(root.querySelector('#kept')!.textContent).toBe('Kept text');
      expect(root.querySelector('#kept-image')!.getAttribute('src')).toBe(
        'https://images.example/photo.png',
      );
    });

    it('keeps the target of a link and adds rel', () => {
      const { container } = render(
        <SafeHtml
          html={
            '<a href="https://news.example/" target="_blank">New tab</a><a href="https://news.example/">Same tab</a>'
          }
          profile={profile}
        />,
      );
      const [newTab, sameTab] = Array.from(container.querySelectorAll('a'));
      expect(newTab.getAttribute('target')).toBe('_blank');
      expect(newTab.getAttribute('rel')).toBe('noopener noreferrer');
      expect(sameTab.hasAttribute('rel')).toBe(false);
    });

    it('keeps the existing rel values of a link with a target', () => {
      const html = '<a href="https://news.example/" target="_blank" rel="external">Link</a>';
      expect(sanitizeHtml(html, profile)).toBe(
        '<a href="https://news.example/" target="_blank" rel="external noopener noreferrer">Link</a>',
      );
    });

    it('keeps inline styles, tables and images', () => {
      const html =
        '<p style="color: #971D29;">Styled</p><table><tbody><tr><td>Cell</td></tr></tbody></table><img src="https://images.example/a.png" width="600">';
      expect(sanitizeHtml(html, profile)).toBe(html);
    });

    it('is unchanged by a second pass', () => {
      const once = sanitizeHtml(reportTemplateOutput + unsupportedMarkup, profile);
      expect(sanitizeHtml(once, profile)).toBe(once);
    });
  });

  describe('article profile', () => {
    it('removes style elements', () => {
      const clean = sanitizeHtml(reportTemplateOutput, 'article');
      expect(clean).not.toContain('<style');
      expect(clean).not.toContain('word-wrap');
    });
  });

  describe('document profile', () => {
    it('keeps the style rules, ids and in-page anchors of the seeded report template output', () => {
      const { container } = render(<SafeHtml html={reportTemplateOutput} profile="document" />);
      const root = container.firstElementChild!;

      const style = root.querySelector('style');
      expect(style).not.toBeNull();
      expect(style!.textContent).toContain('a { text-decoration:none; }');
      expect(style!.textContent).toContain('overflow-wrap: break-word;');

      const ids = Array.from(root.querySelectorAll('[id]')).map((element) => element.id);
      expect(ids).toEqual(['top', 'toc-top', 'section-12', 'toc-item-12-345', 'item-12-345']);
      expect(root.querySelector('#top')!.getAttribute('name')).toBe('top');

      const anchors = Array.from(root.querySelectorAll('a[href^="#"]')).map((a) =>
        a.getAttribute('href'),
      );
      expect(anchors).toEqual(['#section-12', '#item-12-345', '#toc-item-12-345', '#top']);
      anchors.forEach((href) => expect(root.querySelector(href!)).not.toBeNull());

      expect(root.querySelector('center img')!.getAttribute('width')).toBe('600');
    });

    it('keeps the seeded report template output as the browser parses it, adding only rel', () => {
      expect(sanitizeHtml(reportTemplateOutput, 'document')).toBe(
        parsed(reportTemplateOutput).replace(
          'target="_blank">',
          'target="_blank" rel="noopener noreferrer">',
        ),
      );
    });

    it('keeps a style element from a document head', () => {
      const { container } = render(<SafeHtml html={reportTemplateDocument} profile="document" />);
      const root = container.firstElementChild!;
      expect(root.querySelector('style')!.textContent).toContain('a { text-decoration:none; }');
      expect(root.querySelector('#top')).not.toBeNull();
      expect(root.querySelector('a[href="#top"]')).not.toBeNull();
    });

    it('keeps the chart unavailable notice unchanged', () => {
      expect(sanitizeHtml(chartUnavailableNotice, 'document')).toBe(parsed(chartUnavailableNotice));

      const { container } = render(<SafeHtml html={chartUnavailableNotice} profile="document" />);
      const root = container.firstElementChild!;
      expect(root.innerHTML).toBe(parsed(chartUnavailableNotice));
      const table = root.querySelector('table.chart-unavailable')!;
      expect(table.getAttribute('role')).toBe('presentation');
      expect(table.querySelector('td')!.getAttribute('bgcolor')).toBe('#F5F5F5');
      expect(table.querySelector('strong')!.textContent).toBe('Chart unavailable');
    });
  });
});

describe('sanitizeHtml without a profile', () => {
  it('returns the DOMPurify default output', () => {
    expect(sanitizeHtml('<style>p { color: red; }</style><p>Text</p>')).toBe('<p>Text</p>');
    expect(sanitizeHtml('<p>Text</p><style>p { color: red; }</style>')).toBe(
      '<p>Text</p><style>p { color: red; }</style>',
    );
    expect(sanitizeHtml('<a href="https://news.example/" target="_blank">Link</a>')).toBe(
      '<a href="https://news.example/">Link</a>',
    );
  });
});
