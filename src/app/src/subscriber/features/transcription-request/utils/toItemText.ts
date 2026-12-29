/**
 * Prepare an item detail from the address for display as text.
 * @param value The query value.
 * @param maxLength The most characters to show before an ellipsis.
 * @returns The trimmed value, cut at maxLength with an ellipsis, or undefined when empty.
 */
export const toItemText = (value: string | null | undefined, maxLength: number) => {
  const text = value?.trim();
  if (!text) return undefined;
  return text.length > maxLength ? `${text.slice(0, maxLength)}…` : text;
};
