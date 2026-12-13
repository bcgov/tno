import { sanitizeHtml } from '@/shared';

/**
 * The agent's answer ready to display: anything that can run script is removed, and every link
 * (the cited stories link to /view/{id}) opens in a new tab.
 * @param html The answer HTML from the agent.
 * @returns HTML safe to render.
 */
export const formatAnswer = (html?: string | null): string => {
  const clean = sanitizeHtml(html);
  if (!clean) return '';
  const doc = new DOMParser().parseFromString(`<div>${clean}</div>`, 'text/html');
  doc.querySelectorAll('a[href]').forEach((link) => {
    link.setAttribute('target', '_blank');
    link.setAttribute('rel', 'noopener noreferrer');
  });
  return doc.body.firstElementChild?.innerHTML ?? '';
};
