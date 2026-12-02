/** The color a keyword group is highlighted with when none is chosen. */
export const defaultKeywordColor = '#fcba19';

/** A keyword and the color its matches are highlighted with. */
export interface IKeywordColor {
  keyword: string;
  color: string;
}

/**
 * Black or white, whichever is easier to read on the background color.
 * @param color A '#rrggbb' color.
 * @returns '#000' or '#fff'.
 */
export const contrastTextColor = (color: string): string => {
  const hex = /^#?([0-9a-f]{6})$/i.exec(color.trim())?.[1];
  if (!hex) return '#000';
  const [r, g, b] = [0, 2, 4].map((i) => {
    const c = parseInt(hex.slice(i, i + 2), 16) / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  const luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b;
  // Contrast with black (L + 0.05) / 0.05 against white 1.05 / (L + 0.05).
  return (luminance + 0.05) / 0.05 >= 1.05 / (luminance + 0.05) ? '#000' : '#fff';
};

/**
 * The keywords of the enabled groups with each group's color; a keyword in several groups takes the
 * first group's color.
 */
export const keywordColors = (
  groups: { isEnabled: boolean; keywords: string[]; color?: string }[],
): IKeywordColor[] => {
  const result: IKeywordColor[] = [];
  groups
    .filter((g) => g.isEnabled)
    .forEach((g) =>
      g.keywords.forEach((keyword) => {
        if (!result.some((k) => k.keyword.toLowerCase() === keyword.toLowerCase()))
          result.push({ keyword, color: g.color || defaultKeywordColor });
      }),
    );
  return result;
};
