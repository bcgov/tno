import express, { Router } from 'express';
import {
  CategoryScale,
  Colors,
  Legend,
  LinearScale,
  LineElement,
  PointElement,
  Title,
  Tooltip,
} from 'chart.js';
import Chart from 'chart.js/auto';
import { ValidationError, generateBase64 } from './utils';
import { maxBodyBytes } from './utils/limits';
import { ChartTypes } from './charts';
import ChartDataLabels from 'chartjs-plugin-datalabels';

Chart.register(CategoryScale);
Chart.defaults.animation = false;
Chart.defaults.responsive = false;
Chart.defaults.maintainAspectRatio = true;
Chart.register(
  LinearScale,
  PointElement,
  LineElement,
  Title,
  Tooltip,
  Legend,
  ChartDataLabels,
  Colors,
);

const chartTypes: string[] = Object.values(ChartTypes);

/**
 * Read the chart type of a request path.
 * @param value The `type` segment of the path.
 * @returns The chart type.
 * @throws ValidationError when the value is not a chart type of this service.
 */
const chartTypeOf = (value: string) => {
  if (!chartTypes.includes(value)) {
    throw new ValidationError('type', `must be one of: ${chartTypes.join(', ')}`);
  }
  return value as ChartTypes;
};

/** The route that is served without the caller key. */
export const publicRoutes = Router();

/** Readiness and liveness probe endpoint. */
publicRoutes.get('/health', (req, res) => {
  res.sendStatus(200);
});

/** The route that is served to a caller with the key. */
export const chartRoutes = Router();

/**
 * Draw a chart on a canvas and return a base64 string. The body is the chart data as JSON; the
 * `width`, `height` and `options` query parameters are optional.
 */
chartRoutes.post('/base64/:type', express.json({ limit: maxBodyBytes }), (req, res) => {
  const type = chartTypeOf(req.params.type);
  res.send(generateBase64(type, req));
});
