import { applyChartJsOptions } from './applyChartJsOptions';

/**
 * Convert a base64 string value to the JSON object it holds. The text is UTF-8.
 * @param data Base64 string value.
 * @returns Object parsed from 'data'.
 */
export const convertBase64ToJson = (data: string) => {
  return JSON.parse(Buffer.from(data, 'base64').toString('utf8'));
};

/**
 * Convert JSON string value from base64 to ChartJS options, with the defaults and the data label
 * formatter applied.
 * @param data Base64 string value.
 * @returns Object parsed from 'data'.
 * @throws ValidationError when the data label formatter is not one this service has.
 */
export const convertBase64ConfigToChartJsConfig = (data: string) => {
  return applyChartJsOptions(convertBase64ToJson(data));
};

/**
 * Remove the dataset colours that were not set. JSON cannot say 'undefined', so a colour the
 * chart was not given arrives as null, and Chart.js draws a null colour, or one from an empty
 * list, in black. Without the property it picks its own colour, which is what the chart editor
 * in the browser shows.
 * @param data JSON object containing the chart data.
 * @returns The chart data.
 */
export const removeUnsetColors = <T extends { datasets?: any[] }>(data: T): T => {
  const isUnset = (color: unknown) =>
    color === null || (Array.isArray(color) && color.length === 0);
  data?.datasets?.forEach((dataset) => {
    if (isUnset(dataset?.backgroundColor)) delete dataset.backgroundColor;
    if (isUnset(dataset?.borderColor)) delete dataset.borderColor;
  });
  return data;
};

/**
 * Convert JSON object to a base64 string.
 * @param data JSON object that will be converted to base64 string.
 * @returns Base64 string data.
 */
export const convertChartJsConfigToBase64String = (data: object) => {
  const json = JSON.stringify(data);
  const b = Buffer.from(json);
  return b.toString('base64');
};
