import { ValidationError } from './formatters';

/** Largest request body, in bytes (1 MiB). */
export const maxBodyBytes = 1024 * 1024;

/** Largest chart width, in pixels. */
export const maxWidth = 4_000;

/** Largest chart height, in pixels. */
export const maxHeight = 10_000;

/** Largest chart area (width times height), in pixels. */
export const maxArea = 12_000_000;

/** Largest number of datasets in one chart. */
export const maxDatasets = 100;

/** Largest number of labels in one chart. */
export const maxLabels = 2_000;

/** Largest number of points in one chart, counted over all of its datasets. */
export const maxPoints = 20_000;

/** The path of the chart data, which is the request body, in a message. */
export const dataField = 'data';

/**
 * A request that is over one of the limits of this module. `limit` is the name of the constant,
 * `field` is the path of the value in the request when one value is over the limit, and `status`
 * is the HTTP status the request is answered with. The message ends with the name of the limit.
 */
export class LimitError extends Error {
  readonly status = 400;
  readonly limit: string;
  readonly field?: string;

  /**
   * @param limit Name of the constant, for example 'maxWidth'.
   * @param message What the request must keep to. It holds no value from the request.
   * @param field Path of the value in the request, when the limit is on one value.
   */
  constructor(limit: string, message: string, field?: string) {
    super(`${field ? `${field}: ` : ''}${message} (limit ${limit})`);
    this.name = 'LimitError';
    this.limit = limit;
    this.field = field;
  }
}

/** The error for a request body larger than `maxBodyBytes`. */
export const bodyTooLarge = () =>
  new LimitError('maxBodyBytes', `must be ${maxBodyBytes} bytes or less`, dataField);

/**
 * Check the size a chart is asked for: each side is 1 pixel or more, and the width, the height
 * and the area are within their limits.
 * @param width Width in pixels.
 * @param height Height in pixels.
 * @throws ValidationError when a side is below 1, LimitError when a limit is passed.
 */
export const checkChartSize = (width: number, height: number) => {
  if (!(width >= 1)) throw new ValidationError('width', 'must be 1 or more');
  if (!(height >= 1)) throw new ValidationError('height', 'must be 1 or more');
  if (width > maxWidth) throw new LimitError('maxWidth', `must be ${maxWidth} or less`, 'width');
  if (height > maxHeight) {
    throw new LimitError('maxHeight', `must be ${maxHeight} or less`, 'height');
  }
  if (width * height > maxArea) {
    throw new LimitError('maxArea', `width times height must be ${maxArea} or less`);
  }
};

/**
 * Check the size of the canvas a chart is drawn on. The chart options can scale the canvas, so
 * this is checked from the request before a canvas exists and again when Chart.js has sized it.
 * A size that is not a number is refused as well.
 * @param width Width of the canvas in pixels.
 * @param height Height of the canvas in pixels.
 * @throws LimitError when a limit is passed.
 */
export const checkDrawnSize = (width: number, height: number) => {
  const field = 'options';
  if (!(width <= maxWidth)) {
    throw new LimitError(
      'maxWidth',
      `the chart must be drawn ${maxWidth} pixels wide or less`,
      field,
    );
  }
  if (!(height <= maxHeight)) {
    throw new LimitError(
      'maxHeight',
      `the chart must be drawn ${maxHeight} pixels high or less`,
      field,
    );
  }
  if (!(width * height <= maxArea)) {
    throw new LimitError('maxArea', `the chart must be drawn on ${maxArea} pixels or fewer`, field);
  }
};

/** The path of the device pixel ratio in a request. */
const ratioField = 'options.devicePixelRatio';

/**
 * Work out, from the request alone, the size of the canvas Chart.js draws a chart on, so that it
 * can be checked before a canvas exists. The service draws every chart at the requested width and
 * height, each scaled by `devicePixelRatio` when the options set one.
 * @param width Requested width in pixels.
 * @param height Requested height in pixels.
 * @param options The Chart.js options of the request.
 * @returns The width and height of the canvas in pixels.
 * @throws ValidationError when `devicePixelRatio` is set and is not a number above 0.
 */
export const drawnSizeOf = (width: number, height: number, options: Record<string, unknown>) => {
  const value = options.devicePixelRatio;
  const isSet = value !== undefined && value !== null;
  if (isSet && (typeof value !== 'number' || !Number.isFinite(value) || value <= 0)) {
    throw new ValidationError(ratioField, 'must be a number above 0');
  }
  const ratio = isSet ? (value as number) : 1;

  return { width: Math.floor(width * ratio), height: Math.floor(height * ratio) };
};

const isObject = (value: unknown): value is Record<string, unknown> =>
  value !== null && typeof value === 'object' && !Array.isArray(value);

/**
 * Read an optional list from the chart data.
 * @param value The value of the property.
 * @param field Path of the property in the request.
 * @returns The list, which is empty when the property is not set.
 */
const listOf = (value: unknown, field: string): unknown[] => {
  if (value === undefined || value === null) return [];
  if (!Array.isArray(value)) throw new ValidationError(field, 'must be a list');
  return value;
};

/**
 * Check the chart data: it is an object, its labels and datasets are lists, each dataset is an
 * object whose data is a list or an object, and the numbers of datasets, labels and points are
 * within their limits. A dataset's points are the items of its data list, or the properties of its
 * data object.
 * @param data The request body.
 * @returns The chart data.
 * @throws ValidationError when the shape is wrong, LimitError when a limit is passed.
 */
export const checkChartData = (data: unknown): Record<string, unknown> => {
  if (!isObject(data)) throw new ValidationError(dataField, 'must be a JSON object');

  const labels = listOf(data.labels, `${dataField}.labels`);
  if (labels.length > maxLabels) {
    throw new LimitError(
      'maxLabels',
      `must hold ${maxLabels} labels or fewer`,
      `${dataField}.labels`,
    );
  }

  const datasets = listOf(data.datasets, `${dataField}.datasets`);
  if (datasets.length > maxDatasets) {
    throw new LimitError(
      'maxDatasets',
      `must hold ${maxDatasets} datasets or fewer`,
      `${dataField}.datasets`,
    );
  }

  let points = 0;
  datasets.forEach((dataset, index) => {
    const field = `${dataField}.datasets[${index}]`;
    if (!isObject(dataset)) throw new ValidationError(field, 'must be an object');

    const values = dataset.data;
    if (values === undefined || values === null) return;
    if (Array.isArray(values)) points += values.length;
    else if (isObject(values)) points += Object.keys(values).length;
    else throw new ValidationError(`${field}.data`, 'must be a list or an object');

    if (points > maxPoints) {
      throw new LimitError(
        'maxPoints',
        `must hold ${maxPoints} points or fewer in total`,
        `${dataField}.datasets`,
      );
    }
  });

  return data;
};
