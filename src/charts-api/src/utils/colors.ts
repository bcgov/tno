/** The colours of positive, neutral and negative sentiment values. */
export type SentimentPalette = { positive: string; neutral: string; negative: string };

/** The prefix of a sentiment marker: `mmi:sentiment:v1|<positive>|<neutral>|<negative>`. */
export const sentimentMarkerPrefix = 'mmi:sentiment:v1|';

/** The dataset properties whose colours are read. */
const colorProperties = ['backgroundColor', 'borderColor'] as const;

const maxColorLength = 64;
const namedColor = /^[A-Za-z]{1,30}$/;
const hexColor = /^#[0-9A-Fa-f]{3,8}$/;
const functionColor = /^(?:rgb|rgba|hsl|hsla)\([0-9., %/]*\)$/;

const escapeRegExp = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/**
 * The sentiment colour script text that stored chart data may hold, matched exactly with its three
 * colours captured. It is read as text for its colours only.
 */
const sentimentScript = new RegExp(
  '^' +
    escapeRegExp(
      "(ctx,options) => {{ const index = ctx.dataIndex; const value = ctx.dataset.data[index]; if (typeof value === 'number') return value === null ? null : value > 0 ? '",
    ) +
    "([^'\\r\\n]{1,64})" +
    escapeRegExp("' : value === 0 ? '") +
    "([^'\\r\\n]{1,64})" +
    escapeRegExp("' : '") +
    "([^'\\r\\n]{1,64})" +
    escapeRegExp("'; }}") +
    '$',
);

/**
 * Determine whether the value is a colour: a name, a hex value, or an rgb, rgba, hsl or hsla
 * function of numbers, of at most 64 characters.
 * @param color The value to check.
 * @returns True when the value is a colour.
 */
export const isValidColor = (color: unknown): color is string => {
  if (typeof color !== 'string' || color.length === 0 || color.length > maxColorLength) {
    return false;
  }
  return namedColor.test(color) || hexColor.test(color) || functionColor.test(color);
};

/**
 * Read the sentiment palette from a sentiment marker, or from the sentiment colour script text that
 * stored chart data may hold. Each of the three colours must be valid.
 * @param text The string value of a dataset colour.
 * @returns The palette, or undefined when the text is neither.
 */
export const parseSentimentColors = (text: unknown): SentimentPalette | undefined => {
  if (typeof text !== 'string' || text.length === 0) return undefined;

  let colors: string[];
  if (text.startsWith(sentimentMarkerPrefix)) {
    colors = text.slice(sentimentMarkerPrefix.length).split('|');
  } else {
    colors = sentimentScript.exec(text)?.slice(1) ?? [];
  }
  if (colors.length !== 3 || !colors.every(isValidColor)) return undefined;

  const [positive, neutral, negative] = colors;
  return { positive, neutral, negative };
};

/**
 * Give each value the colour of its sentiment: above zero positive, zero neutral, below zero
 * negative, and no value neutral. A value that is not a number is no value.
 * @param palette The sentiment colours.
 * @param values The values of the dataset.
 * @returns One colour for each value.
 */
export const expandSentimentColors = (palette: SentimentPalette, values: unknown): string[] => {
  if (!Array.isArray(values)) return [];
  return values.map((value) => {
    if (typeof value !== 'number') return palette.neutral;
    return value > 0 ? palette.positive : value === 0 ? palette.neutral : palette.negative;
  });
};

/**
 * Prepare the background and border colours of each dataset for Chart.js. A list of colours and a
 * valid colour are kept. A sentiment marker, or the sentiment colour script text, becomes one
 * colour for each value of that dataset. Any other text is removed, so that Chart.js picks the
 * colour, and a warning is logged.
 * @param data JSON object containing the chart data.
 * @returns The chart data.
 */
export const expandDatasetColors = <T extends { datasets?: any[] }>(data: T): T => {
  if (!Array.isArray(data?.datasets)) return data;

  data.datasets.forEach((dataset, index) => {
    if (dataset === null || typeof dataset !== 'object') return;
    for (const property of colorProperties) {
      const color = dataset[property];
      if (typeof color !== 'string' || isValidColor(color)) continue;

      const palette = parseSentimentColors(color);
      if (palette) {
        dataset[property] = expandSentimentColors(palette, dataset.data);
      } else {
        delete dataset[property];
        console.warn(
          `Removed datasets[${index}].${property}: the text is not a colour or a sentiment marker`,
        );
      }
    }
  });
  return data;
};
