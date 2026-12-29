import { IChartSectionSettingsModel } from '@/shared';

import { IChartData } from './IChartData';

const SENTIMENT_MARKER = 'mmi:sentiment:v1|';

/**
 * Read the palette from a sentiment marker, in the order positive, neutral, negative.
 * @param value The colour string from the API.
 * @returns The three colours, or undefined when the value is not a complete marker.
 */
const readPalette = (value: string): string[] | undefined => {
  if (!value.startsWith(SENTIMENT_MARKER)) return undefined;
  const parts = value.slice(SENTIMENT_MARKER.length).split('|');
  return parts.length === 3 && parts.every((part) => part.length > 0) ? parts : undefined;
};

/**
 * Prepare chart data from the API for Chart.js in the browser. The API provides each colour as a
 * list, a colour, or a sentiment marker. A list is kept; a colour string becomes one colour per
 * value, from the marker's palette or the settings palette.
 * @param data The chart data from the API.
 * @param settings The chart settings.
 * @returns The chart data to display.
 */
export const normalizeChartData = (
  data: IChartData,
  settings?: IChartSectionSettingsModel,
): IChartData => {
  const [positive = 'green', neutral = 'gold', negative = 'red'] = settings?.datasetColors ?? [];
  const settingsPalette = [positive, neutral, negative];
  const toColors = (value: any, values: (number | null | undefined)[]) => {
    if (typeof value !== 'string') return value ?? undefined;
    const [positive, neutral, negative] = readPalette(value) ?? settingsPalette;
    return values.map((v) =>
      typeof v !== 'number' ? neutral : v > 0 ? positive : v === 0 ? neutral : negative,
    );
  };
  return {
    ...data,
    datasets: data.datasets.map((dataset: any) => ({
      ...dataset,
      backgroundColor: toColors(dataset.backgroundColor, dataset.data),
      borderColor: toColors(dataset.borderColor, dataset.data),
    })),
  };
};
