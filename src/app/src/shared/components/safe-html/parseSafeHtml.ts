import parse from 'html-react-parser';

import { sanitizeHtml, type SafeHtmlProfile } from '@/shared/utils/sanitizeHtml';

/**
 * React elements for an HTML string, cleaned for display with the given profile first.
 * @param html The HTML to display.
 * @param profile What the HTML may keep: `article` (default) or `document`.
 * @returns The elements (or text) the cleaned HTML describes.
 */
export const parseSafeHtml = (
  html?: string | null,
  profile: SafeHtmlProfile = 'article',
): ReturnType<typeof parse> => parse(sanitizeHtml(html, profile));
