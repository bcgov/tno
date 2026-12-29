import { AddressInfo } from 'net';

import Chart from 'chart.js/auto';
import ChartDataLabels from 'chartjs-plugin-datalabels';
import express, { Request } from 'express';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

import { ChartTypes } from '../charts';
import { ValidationError } from './formatters';
import { generateBase64, generateCanvas } from './generate';

Chart.register(ChartDataLabels);
Chart.defaults.animation = false;
Chart.defaults.responsive = false;

const width = 300;
const height = 200;

const toBase64 = (value: object) => Buffer.from(JSON.stringify(value), 'utf8').toString('base64');

const requestOf = (data: object, options: object = {}) =>
  ({
    method: 'POST',
    query: { width: `${width}`, height: `${height}`, options: toBase64(options) },
    body: structuredClone(data),
  }) as unknown as Request;

const chartData = (backgroundColor: unknown) => ({
  labels: ['Positive', 'Negative'],
  datasets: [{ label: 'Tone', data: [4, -3], backgroundColor }],
});

/** The script text that stored chart data may hold for a sentiment dataset. */
const sentimentScript = (positive: string, neutral: string, negative: string) =>
  '(ctx,options) => {{ ' +
  'const index = ctx.dataIndex; ' +
  'const value = ctx.dataset.data[index]; ' +
  `if (typeof value === 'number') return value === null ? null : value > 0 ? '${positive}' : value === 0 ? '${neutral}' : '${negative}'; ` +
  '}}';

/** Count the pixels of the chart that have exactly this colour. */
const countPixels = (data: object, [red, green, blue]: number[]) => {
  const chart = generateCanvas(ChartTypes.bar, requestOf(data));
  try {
    const pixels = chart.canvas.getContext('2d').getImageData(0, 0, width, height).data;
    let count = 0;
    for (let i = 0; i < pixels.length; i += 4) {
      if (pixels[i] === red && pixels[i + 1] === green && pixels[i + 2] === blue) count++;
    }
    return count;
  } finally {
    chart.destroy();
  }
};

describe('generateBase64', () => {
  it('draws a chart with a named formatter and a sentiment marker', () => {
    const request = requestOf(chartData('mmi:sentiment:v1|#00ff00|#ffff00|#ff0000'), {
      plugins: { datalabels: { formatter: { name: 'percentOfDatasetTotal', decimals: 1 } } },
    });

    expect(generateBase64(ChartTypes.bar, request)).toMatch(
      /^data:image\/png;base64,[A-Za-z0-9+/]+=*$/,
    );
  });

  it.each([
    ["(value) => value + '%'"],
    ['(value) => value'],
    ["(value) => { return value > 0 ? value : ''; }"],
    [
      "(value, ctx) => { const datapoints = ctx.chart.data.datasets[0].data; const total = datapoints.reduce((total, datapoint) => total + datapoint, 0); const percentage = value / total * 100; return percentage.toFixed(2) + '%'; }",
    ],
  ])('draws a chart with the formatter text %j', (formatter) => {
    const request = requestOf(chartData(['#00ff00', '#ff0000']), {
      plugins: { datalabels: { formatter } },
    });

    expect(generateBase64(ChartTypes.pie, request)).toMatch(/^data:image\/png;base64,/);
  });

  it('draws the same chart for a marker, the script text and a list of colours', () => {
    const fromList = generateBase64(ChartTypes.bar, requestOf(chartData(['#00ff00', '#ff0000'])));
    const fromMarker = generateBase64(
      ChartTypes.bar,
      requestOf(chartData('mmi:sentiment:v1|#00ff00|#ffff00|#ff0000')),
    );
    const fromScript = generateBase64(
      ChartTypes.bar,
      requestOf(chartData(sentimentScript('#00ff00', '#ffff00', '#ff0000'))),
    );

    expect(fromMarker).toBe(fromList);
    expect(fromScript).toBe(fromList);
  });

  it('colours each bar by the sentiment of its value', () => {
    const data = chartData('mmi:sentiment:v1|#00ff00|#ffff00|#ff0000');

    expect(countPixels(data, [0, 255, 0])).toBeGreaterThan(100);
    expect(countPixels(data, [255, 0, 0])).toBeGreaterThan(100);
    expect(countPixels(data, [255, 255, 0])).toBe(0);
  });

  it('UnrecognisedFormatter_IsRejected: names the field', () => {
    const request = requestOf(chartData(['#00ff00', '#ff0000']), {
      plugins: { datalabels: { formatter: '(value) => value + 1' } },
    });

    let error: unknown;
    try {
      generateBase64(ChartTypes.bar, request);
    } catch (ex) {
      error = ex;
    }

    expect(error).toBeInstanceOf(ValidationError);
    expect((error as ValidationError).status).toBe(400);
    expect((error as ValidationError).field).toBe('options.plugins.datalabels.formatter');
  });
});

describe('a route that draws a chart', () => {
  const app = express();
  app.use(express.json());
  app.post('/base64/:type', (req, res) => {
    res.send(generateBase64(req.params.type as ChartTypes, req));
  });

  let url: string;
  let close: () => Promise<void>;

  beforeAll(async () => {
    const server = app.listen(0, '127.0.0.1');
    await new Promise((resolve) => server.once('listening', resolve));
    url = `http://127.0.0.1:${(server.address() as AddressInfo).port}/base64/bar`;
    close = () => new Promise((resolve) => server.close(() => resolve()));
  });

  afterAll(() => close());

  const post = (options: object) =>
    fetch(
      `${url}?width=${width}&height=${height}&options=${encodeURIComponent(toBase64(options))}`,
      {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(chartData('mmi:sentiment:v1|green|gold|red')),
      },
    );

  it('answers 200 with the image for a named formatter', async () => {
    const response = await post({ plugins: { datalabels: { formatter: { name: 'identity' } } } });

    expect(response.status).toBe(200);
    expect(await response.text()).toMatch(/^data:image\/png;base64,/);
  });

  it.each([['(value) => value + 1'], [{ name: 'currency' }]])(
    'UnrecognisedFormatter_IsRejected: answers 400 for %j',
    async (formatter) => {
      const response = await post({ plugins: { datalabels: { formatter } } });

      expect(response.status).toBe(400);
    },
  );
});
