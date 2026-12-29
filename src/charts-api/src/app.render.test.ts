import { AddressInfo } from 'net';

import { createCanvas } from 'canvas';
import Chart from 'chart.js/auto';
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest';

import { createApp } from './app';
import { maxBodyBytes, maxDatasets, maxLabels, maxPoints } from './utils/limits';

// The canvas factory is wrapped so that a test can tell whether a canvas was created.
vi.mock('canvas', async (importOriginal) => {
  const actual = await importOriginal<typeof import('canvas')>();
  return { ...actual, createCanvas: vi.fn(actual.createCanvas) };
});

const canvasFactory = vi.mocked(createCanvas);

const key = 'caller-key-used-by-these-tests-only-0123456789';
const headerName = 'X-Charts-Key';

const toBase64 = (value: unknown) => Buffer.from(JSON.stringify(value), 'utf8').toString('base64');

const chartData = {
  labels: ['Monday', 'Tuesday', 'Wednesday'],
  datasets: [{ label: 'Stories', data: [12, 19, 7], backgroundColor: '#4e79a7' }],
};

const listOf = (length: number) => Array.from({ length }, () => 1);

let baseUrl: string;
let close: () => Promise<void>;

beforeAll(async () => {
  const server = createApp({ callerKey: key }).listen(0, '127.0.0.1');
  await new Promise((resolve) => server.once('listening', resolve));
  baseUrl = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
  close = () => new Promise((resolve) => server.close(() => resolve()));
});

afterAll(() => close());

afterEach(() => {
  vi.restoreAllMocks();
});

type Send = {
  method?: string;
  /** The value of the key header; null sends no header. */
  callerKey?: string | null;
  /** The body as an object, or as text that is sent as it is. */
  body?: unknown;
  contentType?: string;
};

const send = (path: string, { method = 'POST', callerKey = key, body, contentType }: Send = {}) => {
  const headers: Record<string, string> = {};
  if (callerKey !== null) headers[headerName] = callerKey;
  if (body !== undefined) headers['Content-Type'] = contentType ?? 'application/json';
  return fetch(`${baseUrl}${path}`, {
    method,
    headers,
    body: body === undefined || typeof body === 'string' ? body : JSON.stringify(body),
  });
};

/** Post a chart to `POST /base64/bar` with the key. */
const draw = (query = '', body: unknown = chartData) => send(`/base64/bar${query}`, { body });

const optionsQuery = (options: unknown) => `?options=${encodeURIComponent(toBase64(options))}`;

/** The status, the content type and the parsed JSON body of an error response. */
const errorOf = async (response: Response) => ({
  status: response.status,
  contentType: response.headers.get('content-type') ?? '',
  body: (await response.json()) as Record<string, unknown>,
});

/** The size of the PNG in a data URL. */
const pngSize = (dataUrl: string) => {
  const png = Buffer.from(dataUrl.slice('data:image/png;base64,'.length), 'base64');
  return { width: png.readUInt32BE(16), height: png.readUInt32BE(20) };
};

describe('GET /health', () => {
  it('answers 200 without the caller key', async () => {
    const response = await send('/health', { method: 'GET', callerKey: null });

    expect(response.status).toBe(200);
  });

  it('answers 200 with a trailing slash', async () => {
    const response = await send('/health/', { method: 'GET', callerKey: null });

    expect(response.status).toBe(200);
  });
});

describe('the caller key', () => {
  it('draws a chart when the header holds the key with whitespace around it', async () => {
    const response = await send('/base64/bar', { callerKey: `  ${key} `, body: chartData });

    expect(response.status).toBe(200);
  });

  it.each([
    ['no key', null],
    ['another key', 'another-key-of-a-usable-length-0123456789'],
    ['an empty key', ''],
  ])('answers 401 for a chart request with %s', async (_, callerKey) => {
    const response = await send('/base64/bar', { callerKey, body: chartData });

    expect(await errorOf(response)).toEqual({
      status: 401,
      contentType: expect.stringContaining('application/json'),
      body: { error: 'unauthorized' },
    });
  });

  it.each([
    ['GET', '/'],
    ['GET', '/favicon.ico'],
    ['GET', '/base64/bar'],
    ['POST', '/health'],
    ['POST', '/other'],
  ])('answers 401 for %s %s without the key', async (method, path) => {
    const response = await send(path, { method, callerKey: null });

    expect(response.status).toBe(401);
    expect(await response.json()).toEqual({ error: 'unauthorized' });
  });

  it('answers 401 before the body is read', async () => {
    const response = await send('/base64/bar', { callerKey: null, body: '{ not json' });

    expect(response.status).toBe(401);
  });

  it('accepts the key when the configured value ends in a line break', async () => {
    const server = createApp({ callerKey: `${key}\n` }).listen(0, '127.0.0.1');
    await new Promise((resolve) => server.once('listening', resolve));
    const url = `http://127.0.0.1:${(server.address() as AddressInfo).port}/base64/bar`;
    const post = (callerKey: string) =>
      fetch(url, {
        method: 'POST',
        headers: { [headerName]: callerKey, 'Content-Type': 'application/json' },
        body: JSON.stringify(chartData),
      });

    try {
      expect((await post(key)).status).toBe(200);
      expect((await post(`${key}x`)).status).toBe(401);
    } finally {
      await new Promise<void>((resolve) => server.close(() => resolve()));
    }
  });

  it('refuses to create the application without a usable key', () => {
    expect(() => createApp({ callerKey: undefined })).toThrow('CHARTS_API_KEY is not set.');
    expect(() => createApp({ callerKey: 'too-short' })).toThrow('at least 32 characters');
  });
});

describe('POST /base64/:type', () => {
  it('answers 200 with the chart as a PNG data URL', async () => {
    const response = await draw('?width=300&height=200');
    const text = await response.text();

    expect(response.status).toBe(200);
    expect(text).toMatch(/^data:image\/png;base64,[A-Za-z0-9+/]+=*$/);
    expect(pngSize(text)).toEqual({ width: 300, height: 200 });
  });

  it('answers the same chart with a trailing slash in the path', async () => {
    const withoutSlash = await send('/base64/bar?width=300&height=200', { body: chartData });
    const withSlash = await send('/base64/bar/?width=300&height=200', { body: chartData });

    expect(withSlash.status).toBe(200);
    expect(await withSlash.text()).toBe(await withoutSlash.text());
  });

  it('draws 600 by 400 pixels when no size is given', async () => {
    const response = await draw(`?&options=${encodeURIComponent(toBase64({}))}`);

    expect(response.status).toBe(200);
    expect(pngSize(await response.text())).toEqual({ width: 600, height: 400 });
  });

  it.each([
    ['bar'],
    ['bubble'],
    ['doughnut'],
    ['line'],
    ['pie'],
    ['polarArea'],
    ['radar'],
    ['scatter'],
  ])('draws the chart type %s', async (type) => {
    const response = await send(`/base64/${type}?width=300&height=200`, { body: chartData });

    expect(response.status).toBe(200);
    expect(await response.text()).toMatch(/^data:image\/png;base64,/);
  });

  it.each([['table'], ['Bar'], ['area'], ['bar.png']])(
    'answers 400 naming type for the type %s',
    async (type) => {
      const response = await send(`/base64/${type}`, { body: chartData });

      expect(await errorOf(response)).toEqual({
        status: 400,
        contentType: expect.stringContaining('application/json'),
        body: {
          error:
            'type: must be one of: bar, bubble, doughnut, line, pie, polarArea, radar, scatter',
          field: 'type',
        },
      });
    },
  );

  it('draws a chart without data labels when the options hold false for them', async () => {
    const options = { plugins: { datalabels: false } };
    const withLabels = { plugins: { datalabels: { labels: { title: { display: true } } } } };

    const response = await draw(`${optionsQuery(options)}&width=300&height=200`);
    const labelled = await draw(`${optionsQuery(withLabels)}&width=300&height=200`);
    const text = await response.text();

    expect(response.status).toBe(200);
    expect(text).toMatch(/^data:image\/png;base64,/);
    expect(text).not.toBe(await labelled.text());
  });

  it('keeps no chart after a request', async () => {
    await (await draw('?width=300&height=200')).text();

    expect(Object.keys(Chart.instances)).toHaveLength(0);
  });
});

describe('paths and methods the service does not serve', () => {
  it.each([
    ['GET', '/'],
    ['GET', '/base64/bar'],
    ['GET', '/base64'],
    ['POST', '/base64'],
    ['PUT', '/base64/bar'],
    ['GET', '/graph'],
    ['POST', '/graph/bar'],
    ['POST', '/data'],
    ['POST', '/health'],
    ['POST', '/base64/bar/more'],
  ])('answers 404 for %s %s with the key', async (method, path) => {
    const response = await send(path, { method, body: method === 'GET' ? undefined : chartData });

    expect(await errorOf(response)).toEqual({
      status: 404,
      contentType: expect.stringContaining('application/json'),
      body: { error: 'not found' },
    });
  });
});

describe('the limits of a chart request', () => {
  it.each([
    ['a width at the limit', '?width=4000&height=100'],
    ['a height at the limit', '?width=100&height=10000'],
    ['an area at the limit', '?width=4000&height=3000'],
  ])(
    'draws a chart with %s',
    async (_, query) => {
      const response = await draw(query);

      expect(response.status).toBe(200);
      expect(await response.text()).toMatch(/^data:image\/png;base64,/);
    },
    60_000,
  );

  it.each([
    [
      'a width over the limit',
      '?width=4001&height=100',
      'width: must be 4000 or less (limit maxWidth)',
      'width',
    ],
    [
      'a height over the limit',
      '?width=100&height=10001',
      'height: must be 10000 or less (limit maxHeight)',
      'height',
    ],
    [
      'an area over the limit',
      '?width=4000&height=3001',
      'width times height must be 12000000 or less (limit maxArea)',
      undefined,
    ],
    ['a width of zero', '?width=0', 'width: must be 1 or more', 'width'],
    ['a height of zero', '?height=0', 'height: must be 1 or more', 'height'],
    ['a width that is not a number', '?width=wide', 'width: must be a whole number', 'width'],
    ['a height with a unit', '?height=400px', 'height: must be a whole number', 'height'],
    ['a width given twice', '?width=300&width=400', 'width: must be given once', 'width'],
  ])('answers 400 for %s', async (_, query, error, field) => {
    const response = await draw(query);

    expect(await errorOf(response)).toEqual({
      status: 400,
      contentType: expect.stringContaining('application/json'),
      body: field ? { error, field } : { error },
    });
  });

  it('draws a chart with datasets, labels and points at their limits', async () => {
    const pointsEach = maxPoints / maxDatasets;
    const body = {
      labels: listOf(maxLabels).map((_, index) => `${index}`),
      datasets: Array.from({ length: maxDatasets }, () => ({ data: listOf(pointsEach) })),
    };

    const response = await draw('?width=300&height=200', body);

    expect(response.status).toBe(200);
    expect(await response.text()).toMatch(/^data:image\/png;base64,/);
  });

  it.each([
    [
      'labels over the limit',
      { labels: listOf(maxLabels + 1), datasets: [] },
      'data.labels: must hold 2000 labels or fewer (limit maxLabels)',
      'data.labels',
    ],
    [
      'datasets over the limit',
      { datasets: Array.from({ length: maxDatasets + 1 }, () => ({ data: [1] })) },
      'data.datasets: must hold 100 datasets or fewer (limit maxDatasets)',
      'data.datasets',
    ],
    [
      'points over the limit',
      { datasets: [{ data: listOf(maxPoints) }, { data: [1] }] },
      'data.datasets: must hold 20000 points or fewer in total (limit maxPoints)',
      'data.datasets',
    ],
    [
      'labels that are not a list',
      { labels: 'text' },
      'data.labels: must be a list',
      'data.labels',
    ],
    [
      'a dataset that is not an object',
      { datasets: [5] },
      'data.datasets[0]: must be an object',
      'data.datasets[0]',
    ],
    ['a body that is a list', [1, 2], 'data: must be a JSON object', 'data'],
  ])('answers 400 for %s', async (_, body, error, field) => {
    const response = await draw('', body);

    expect(await errorOf(response)).toEqual({
      status: 400,
      contentType: expect.stringContaining('application/json'),
      body: { error, field },
    });
  });

  it('draws a chart from a body at the size limit', async () => {
    const json = JSON.stringify(chartData);
    const body = json + ' '.repeat(maxBodyBytes - Buffer.byteLength(json));
    expect(Buffer.byteLength(body)).toBe(maxBodyBytes);

    const response = await draw('?width=300&height=200', body);

    expect(response.status).toBe(200);
    expect(await response.text()).toMatch(/^data:image\/png;base64,/);
  });

  it('answers 400 naming the limit for a body over the size limit', async () => {
    const json = JSON.stringify(chartData);
    const body = json + ' '.repeat(maxBodyBytes + 1 - Buffer.byteLength(json));

    const response = await draw('', body);

    expect(await errorOf(response)).toEqual({
      status: 400,
      contentType: expect.stringContaining('application/json'),
      body: { error: 'data: must be 1048576 bytes or less (limit maxBodyBytes)', field: 'data' },
    });
  });

  it('draws a chart at twice the size when the options scale it by 2 within the limits', async () => {
    canvasFactory.mockClear();

    const response = await draw(`${optionsQuery({ devicePixelRatio: 2 })}&width=300&height=200`);

    expect(response.status).toBe(200);
    expect(pngSize(await response.text())).toEqual({ width: 600, height: 400 });
    expect(canvasFactory).toHaveBeenCalledTimes(1);
  });

  it('draws a chart that asks to be responsive at the requested size, scaled once', async () => {
    const options = { responsive: true, devicePixelRatio: 2 };

    const response = await draw(`${optionsQuery(options)}&width=600&height=400`);

    expect(response.status).toBe(200);
    expect(pngSize(await response.text())).toEqual({ width: 1200, height: 800 });
  });

  it('draws a pie chart that asks to be responsive at the requested width and height', async () => {
    const response = await send(
      `/base64/pie${optionsQuery({ responsive: true })}&width=4000&height=100`,
      { body: chartData },
    );

    expect(response.status).toBe(200);
    expect(pngSize(await response.text())).toEqual({ width: 4000, height: 100 });
  });

  it('draws the same chart whether or not the options ask for it to be responsive', async () => {
    const size = '&width=300&height=200';

    const plain = await draw(`${optionsQuery({})}${size}`);
    const responsive = await draw(`${optionsQuery({ responsive: true })}${size}`);

    expect(responsive.status).toBe(200);
    expect(await responsive.text()).toBe(await plain.text());
  });

  it.each([[0.0001], [0.1], [2], [0], [-2], ['text'], [null], [false], [{ value: 2 }]])(
    'draws the requested size whatever aspectRatio the options hold (%j)',
    async (aspectRatio) => {
      const options = { responsive: true, maintainAspectRatio: true, aspectRatio };

      const response = await draw(`${optionsQuery(options)}&width=300&height=200`);

      expect(response.status).toBe(200);
      expect(pngSize(await response.text())).toEqual({ width: 300, height: 200 });
    },
  );

  it.each([
    [
      'scale the width over the limit',
      { devicePixelRatio: 2 },
      '&width=2001&height=100',
      'options: the chart must be drawn 4000 pixels wide or less (limit maxWidth)',
    ],
    [
      'scale the height over the limit',
      { devicePixelRatio: 2 },
      '&width=100&height=5001',
      'options: the chart must be drawn 10000 pixels high or less (limit maxHeight)',
    ],
    [
      'scale the area over the limit',
      { devicePixelRatio: 2 },
      '&width=2000&height=1501',
      'options: the chart must be drawn on 12000000 pixels or fewer (limit maxArea)',
    ],
    [
      'scale the chart by a large ratio',
      { devicePixelRatio: 100 },
      '&width=600&height=400',
      'options: the chart must be drawn 4000 pixels wide or less (limit maxWidth)',
    ],
    [
      'scale the chart by a large ratio and ask for it to be responsive',
      { devicePixelRatio: 100, responsive: true },
      '&width=600&height=400',
      'options: the chart must be drawn 4000 pixels wide or less (limit maxWidth)',
    ],
  ])(
    'answers 400 before a canvas is created when the options %s',
    async (_, options, size, error) => {
      canvasFactory.mockClear();

      const response = await draw(`${optionsQuery(options)}${size}`);

      expect(await errorOf(response)).toEqual({
        status: 400,
        contentType: expect.stringContaining('application/json'),
        body: { error, field: 'options' },
      });
      expect(canvasFactory).not.toHaveBeenCalled();
      expect(Object.keys(Chart.instances)).toHaveLength(0);
    },
  );

  it.each([[0], [-1], ['text'], ['2'], [true], [false], [[2]], [{ value: 2 }]])(
    'answers 400 naming options.devicePixelRatio when it is %j',
    async (devicePixelRatio) => {
      canvasFactory.mockClear();

      const response = await draw(optionsQuery({ devicePixelRatio }));

      expect(await errorOf(response)).toEqual({
        status: 400,
        contentType: expect.stringContaining('application/json'),
        body: {
          error: 'options.devicePixelRatio: must be a number above 0',
          field: 'options.devicePixelRatio',
        },
      });
      expect(canvasFactory).not.toHaveBeenCalled();
    },
  );

  // Chart.js rounds a scaled side to one decimal place, so the canvas can be a pixel larger than
  // the size worked out from the request. The check made when Chart.js has sized the chart
  // answers these.
  it.each([
    ['', { devicePixelRatio: 1.600384 }],
    [
      ' and the options turn its plugins off',
      { devicePixelRatio: 1.600384, plugins: { drawnSizeLimit: false } },
    ],
  ])('answers 400 when Chart.js sizes the canvas a pixel over a limit%s', async (_, options) => {
    const response = await draw(`${optionsQuery(options)}&width=2500&height=100`);

    expect(await errorOf(response)).toEqual({
      status: 400,
      contentType: expect.stringContaining('application/json'),
      body: {
        error: 'options: the chart must be drawn 4000 pixels wide or less (limit maxWidth)',
        field: 'options',
      },
    });
    expect(Object.keys(Chart.instances)).toHaveLength(0);
  });
});

describe('a request that cannot be read', () => {
  it('answers 400 with fixed text for a body that is not JSON', async () => {
    const response = await draw('', '{ "labels": [sample text');
    const { status, body } = await errorOf(response);

    expect(status).toBe(400);
    expect(body).toEqual({ error: 'data: must be valid JSON', field: 'data' });
    expect(JSON.stringify(body)).not.toContain('sample text');
  });

  it.each([
    ['text that is not base64', '?options=%25%25%25'],
    [
      'base64 of text that is not JSON',
      `?options=${encodeURIComponent(Buffer.from('{ sample text').toString('base64'))}`,
    ],
    ['base64 of a JSON list', `?options=${encodeURIComponent(toBase64([1, 2]))}`],
    ['base64 of a JSON number', `?options=${encodeURIComponent(toBase64(5))}`],
    ['base64 of JSON null', `?options=${encodeURIComponent(toBase64(null))}`],
    ['an empty value', '?options='],
  ])('answers 400 naming options for %s', async (_, query) => {
    const response = await draw(query);

    expect(await errorOf(response)).toEqual({
      status: 400,
      contentType: expect.stringContaining('application/json'),
      body: { error: 'options: must be the base64 text of a JSON object', field: 'options' },
    });
  });

  it.each([
    [
      'plugin options that are not an object',
      { plugins: 5 },
      'options.plugins: must be an object',
      'options.plugins',
    ],
    [
      'plugin options of null',
      { plugins: null },
      'options.plugins: must be an object',
      'options.plugins',
    ],
    [
      'data label options that are neither an object nor false',
      { plugins: { datalabels: true } },
      'options.plugins.datalabels: must be an object, or false for no data labels',
      'options.plugins.datalabels',
    ],
    [
      'data label options of null',
      { plugins: { datalabels: null } },
      'options.plugins.datalabels: must be an object, or false for no data labels',
      'options.plugins.datalabels',
    ],
  ])('answers 400 naming the field for %s', async (_, options, error, field) => {
    const response = await draw(optionsQuery(options));

    expect(await errorOf(response)).toEqual({
      status: 400,
      contentType: expect.stringContaining('application/json'),
      body: { error, field },
    });
  });

  it('answers 400 naming options when they are given twice', async () => {
    const options = encodeURIComponent(toBase64({}));

    const response = await draw(`?options=${options}&options=${options}`);

    expect((await errorOf(response)).body).toEqual({
      error: 'options: must be given once',
      field: 'options',
    });
  });

  it('UnrecognisedFormatter_IsRejected: answers 400 naming the field', async () => {
    const options = { plugins: { datalabels: { formatter: { name: 'currency' } } } };

    const response = await draw(optionsQuery(options));
    const { status, body } = await errorOf(response);

    expect(status).toBe(400);
    expect(body.field).toBe('options.plugins.datalabels.formatter.name');
    expect(body.error).toMatch(/^options\.plugins\.datalabels\.formatter\.name: must be one of: /);
    expect(JSON.stringify(body)).not.toContain('currency');
  });

  it('answers 415 with fixed text for a body in a character set it does not read', async () => {
    const response = await send('/base64/bar', {
      body: JSON.stringify(chartData),
      contentType: 'application/json; charset=sample',
    });

    expect(await errorOf(response)).toEqual({
      status: 415,
      contentType: expect.stringContaining('application/json'),
      body: { error: 'unsupported media type' },
    });
  });
});

describe('a chart that cannot be drawn', () => {
  it('answers 500 with a fixed message, no detail and no stack, and keeps no chart', async () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {});
    const options = { scales: { x: { type: 'sampleScale' } } };

    const response = await draw(optionsQuery(options));
    const text = await response.clone().text();

    expect(await errorOf(response)).toEqual({
      status: 500,
      contentType: expect.stringContaining('application/json'),
      body: { error: 'internal error' },
    });
    expect(text).toBe('{"error":"internal error"}');
    expect(text).not.toContain('sampleScale');
    expect(log).toHaveBeenCalledTimes(1);
    expect(Object.keys(Chart.instances)).toHaveLength(0);
  });

  it('draws the next chart', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    await draw(optionsQuery({ scales: { x: { type: 'sampleScale' } } }));

    const response = await draw('?width=300&height=200');

    expect(response.status).toBe(200);
  });
});
