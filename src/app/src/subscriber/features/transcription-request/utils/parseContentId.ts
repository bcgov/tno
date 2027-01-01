/**
 * Read a content id from the route.
 * @param value The route value.
 * @returns The id when the value is a positive integer, otherwise undefined.
 */
export const parseContentId = (value?: string): number | undefined => {
  if (!value || !/^[1-9]\d*$/.test(value)) return undefined;
  const id = Number(value);
  return Number.isSafeInteger(id) ? id : undefined;
};
