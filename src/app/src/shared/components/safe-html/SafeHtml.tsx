import React from 'react';

import { sanitizeHtml, type SafeHtmlProfile } from '@/shared/utils/sanitizeHtml';

export interface ISafeHtmlProps extends Omit<
  React.HTMLAttributes<HTMLElement>,
  'children' | 'dangerouslySetInnerHTML'
> {
  /** The HTML to display. */
  html?: string | null;
  /** What the HTML may keep: `article` (default) or `document`. */
  profile?: SafeHtmlProfile;
  /** Class name of the element that holds the HTML. */
  className?: string;
  /** The element that holds the HTML (default `div`). */
  as?: React.ElementType;
}

/**
 * Displays an HTML string inside an element, cleaned for display with the given profile.
 * @param props Component properties.
 * @returns A new instance of a SafeHtml component.
 */
export const SafeHtml: React.FC<ISafeHtmlProps> = ({
  html,
  profile = 'article',
  className,
  as: Element = 'div',
  ...rest
}) => {
  const clean = React.useMemo(() => sanitizeHtml(html, profile), [html, profile]);
  return <Element {...rest} className={className} dangerouslySetInnerHTML={{ __html: clean }} />;
};
