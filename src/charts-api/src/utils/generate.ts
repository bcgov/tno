import { Request } from 'express';
import { Chart, ChartConfiguration, Plugin } from 'chart.js';
import { ChartCanvas, ChartTypes } from '../charts';
import { applyChartJsOptions } from './applyChartJsOptions';
import { expandDatasetColors } from './colors';
import { convertBase64ToJson, removeUnsetColors } from './data';
import { ValidationError } from './formatters';
import { checkChartData, checkChartSize, checkDrawnSize } from './limits';
import { getInt, getString } from './parseQuery';

/** The size of a chart, in pixels, when the request does not give one. */
const defaultWidth = 600;
const defaultHeight = 400;

/** The path of the chart options in a request. */
const optionsField = 'options';

/**
 * Check the size Chart.js has given a chart against the limits. The chart options can scale the
 * canvas (`devicePixelRatio`) or change its height (`responsive` with `aspectRatio`). The canvas
 * keeps its size when it is asked for one it cannot have, so the size the chart is laid out for is
 * checked as well.
 * @param chart The chart.
 * @throws LimitError when a limit is passed.
 */
const checkSizedChart = (chart: Chart) => {
  const ratio = chart.currentDevicePixelRatio || 1;
  checkDrawnSize(
    Math.max(chart.canvas.width, Math.floor(chart.width * ratio)),
    Math.max(chart.canvas.height, Math.floor(chart.height * ratio)),
  );
};

/**
 * Checks the size of each chart when Chart.js has sized it and before it draws: `resize` follows
 * each change of size of a responsive chart, and `afterInit` the sizing of any other.
 */
const drawnSizeLimit: Plugin = {
  id: 'drawnSizeLimit',
  resize: checkSizedChart,
  afterInit: checkSizedChart,
};

/**
 * Read the chart options of a request: the `options` query parameter, which is the base64 text of
 * a JSON object, with the defaults and the data label formatter applied.
 * @param req HTTP request.
 * @returns The Chart.js options.
 * @throws ValidationError when the parameter is not the base64 text of a JSON object, or the data
 * label formatter is not one this service has.
 */
const readOptions = (req: Request) => {
  const base64Options = getString(req, optionsField);
  if (base64Options === undefined) return applyChartJsOptions({});

  let options: unknown;
  try {
    options = convertBase64ToJson(base64Options);
  } catch {
    options = undefined;
  }
  if (options === null || typeof options !== 'object' || Array.isArray(options)) {
    throw new ValidationError(optionsField, 'must be the base64 text of a JSON object');
  }
  return applyChartJsOptions(options);
};

/**
 * Read the chart options of a request and keep the size check on: Chart.js turns a plugin off
 * when the options hold `false` under its id.
 * @param req HTTP request.
 * @returns The Chart.js options.
 */
const readCheckedOptions = (req: Request) => {
  const options = readOptions(req);
  options.plugins[drawnSizeLimit.id] = {};
  return options;
};

/**
 * Destroy the Chart.js chart of a canvas and release its memory. Chart.js keeps every chart it
 * creates until the chart is destroyed, including one that failed while it was being created.
 * @param canvas The canvas.
 */
const destroyChart = (canvas: ChartCanvas) => {
  canvas.destroy();
  Chart.getChart(canvas.canvas as any)?.destroy();
};

/**
 * Generate a chart on a canvas. The request is checked against the limits before the chart is
 * drawn: the size from the `width` and `height` query parameters, and the chart data in the body.
 * The caller destroys the canvas that is returned.
 * @param type Chart.js graph type.
 * @param req HTTP request.
 * @returns A ChartCanvas object.
 * @throws ValidationError or LimitError when the request cannot be drawn.
 */
export function generateCanvas(type: ChartTypes, req: Request) {
  const width = getInt(req, 'width') ?? defaultWidth;
  const height = getInt(req, 'height') ?? defaultHeight;
  checkChartSize(width, height);

  const data: any = checkChartData(req.body);
  const options = readCheckedOptions(req);

  const config = {
    type,
    data: removeUnsetColors(expandDatasetColors(data)),
    options,
    plugins: [drawnSizeLimit],
  } as ChartConfiguration;

  const canvas = new ChartCanvas(width, height);
  try {
    canvas.applyChart(config);
  } catch (error) {
    destroyChart(canvas);
    throw error;
  }
  return canvas;
}

/**
 * Generate a chart on a canvas and convert it to a base64 string that represents an image.
 * @param type Chart.js graph type.
 * @param req HTTP request.
 * @returns Base64 string.
 * @throws ValidationError or LimitError when the request cannot be drawn.
 */
export function generateBase64(type: ChartTypes, req: Request) {
  const canvas = generateCanvas(type, req);
  try {
    return canvas.toDataURL();
  } finally {
    destroyChart(canvas);
  }
}
