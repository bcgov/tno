import DOMPurify, { type Config } from 'dompurify';

/**
 * How much of an HTML string is kept when it is displayed.
 * - `article`: content and messages. DOMPurify's defaults without `style` elements, frames,
 *   embedded objects or form controls.
 * - `document`: rendered reports and notifications. The same as `article`, and `style` elements
 *   are kept wherever they appear, including at the start of the string or in a document head.
 */
export type SafeHtmlProfile = 'article' | 'document';

/** Form controls are never displayed from HTML: the page that shows the HTML owns its forms. */
const formElements = [
  'form',
  'input',
  'button',
  'select',
  'option',
  'optgroup',
  'textarea',
  'fieldset',
  'datalist',
  'output',
];

/** Elements both profiles remove. */
const forbiddenElements = ['iframe', 'frame', 'frameset', 'object', 'embed', ...formElements];

const profiles: Record<SafeHtmlProfile, Config> = {
  article: {
    FORBID_TAGS: ['style', ...forbiddenElements],
    ADD_ATTR: ['target'],
  },
  document: {
    FORBID_TAGS: forbiddenElements,
    ADD_TAGS: ['style'],
    ADD_ATTR: ['target'],
    // Parse the string as body content, so a leading `<style>` or one in a `<head>` stays in the
    // output instead of being placed in a head that is discarded.
    FORCE_BODY: true,
  },
};

const linkRel = ['noopener', 'noreferrer'];

/**
 * A DOMPurify instance of its own for the profiles, so its hook does not change the output of
 * the one-argument `sanitizeHtml` (which uses the default instance).
 */
let profilePurifier: ReturnType<typeof DOMPurify> | undefined;

const getProfilePurifier = () => {
  if (!profilePurifier) {
    profilePurifier = DOMPurify(window);
    // An element that opens its link in another browsing context does not give that context
    // access to this page or the address it came from.
    profilePurifier.addHook('afterSanitizeAttributes', (node) => {
      if (!(node instanceof Element) || !node.hasAttribute('target')) return;
      const rel = (node.getAttribute('rel') ?? '').split(/\s+/).filter((value) => !!value);
      linkRel.forEach((value) => {
        if (!rel.some((existing) => existing.toLowerCase() === value)) rel.push(value);
      });
      node.setAttribute('rel', rel.join(' '));
    });
  }
  return profilePurifier;
};

/**
 * HTML a user wrote, with anything that can run JavaScript removed: script elements, event
 * handler attributes (onclick, onerror, ...), and javascript: URLs. Markup and text are kept, so
 * the HTML still displays as written.
 *
 * With a profile the HTML is cleaned for display by the `SafeHtml` component: see
 * `SafeHtmlProfile` for what each one keeps. Links with a `target` keep it and are given
 * `rel="noopener noreferrer"`.
 * @param html The HTML to clean.
 * @param profile The display profile. Without one, DOMPurify's defaults are used.
 * @returns The HTML without script.
 */
export const sanitizeHtml = (html?: string | null, profile?: SafeHtmlProfile): string => {
  if (!html) return '';
  if (!profile) return DOMPurify.sanitize(html);
  return getProfilePurifier().sanitize(html, profiles[profile]);
};
