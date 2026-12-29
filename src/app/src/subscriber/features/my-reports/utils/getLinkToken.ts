/**
 * Read the report link token from the fragment of an emailed report link (`#g=<token>`).
 * The token is read from the fragment only, never from the query string.
 * @param hash The fragment of the address, with or without the leading '#'.
 * @returns The token, or undefined when the fragment has none.
 */
export const getLinkToken = (hash: string): string | undefined => {
  const token = new URLSearchParams(hash.replace(/^#/, '')).get('g');
  return token ? token : undefined;
};
