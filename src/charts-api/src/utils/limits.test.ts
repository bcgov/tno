import { describe, expect, it } from 'vitest';

import { ValidationError } from './formatters';
import {
  LimitError,
  bodyTooLarge,
  checkChartData,
  checkChartSize,
  checkDrawnSize,
  drawnSizeOf,
  maxArea,
  maxBodyBytes,
  maxDatasets,
  maxHeight,
  maxLabels,
  maxPoints,
  maxWidth,
} from './limits';

/** The error a check ends with, or undefined when it passes. */
const errorOf = (check: () => unknown) => {
  try {
    check();
  } catch (error) {
    return error;
  }
  return undefined;
};

const expectLimit = (check: () => unknown, limit: string, field?: string) => {
  const error = errorOf(check);
  expect(error).toBeInstanceOf(LimitError);
  expect((error as LimitError).status).toBe(400);
  expect((error as LimitError).limit).toBe(limit);
  expect((error as LimitError).field).toBe(field);
  expect((error as LimitError).message).toContain(`(limit ${limit})`);
};

const expectInvalid = (check: () => unknown, field: string) => {
  const error = errorOf(check);
  expect(error).toBeInstanceOf(ValidationError);
  expect((error as ValidationError).field).toBe(field);
};

const listOf = (length: number) => Array.from({ length }, () => 1);

const datasetsOf = (count: number, pointsEach: number) =>
  Array.from({ length: count }, () => ({ data: listOf(pointsEach) }));

describe('the limits', () => {
  it('have the agreed values', () => {
    expect(maxBodyBytes).toBe(1_048_576);
    expect(maxWidth).toBe(4_000);
    expect(maxHeight).toBe(10_000);
    expect(maxArea).toBe(12_000_000);
    expect(maxDatasets).toBe(100);
    expect(maxLabels).toBe(2_000);
    expect(maxPoints).toBe(20_000);
  });

  it('names the body limit in its error', () => {
    const error = bodyTooLarge();

    expect(error.limit).toBe('maxBodyBytes');
    expect(error.field).toBe('data');
    expect(error.message).toBe('data: must be 1048576 bytes or less (limit maxBodyBytes)');
  });
});

describe('checkChartSize', () => {
  it('accepts the default size', () => {
    expect(errorOf(() => checkChartSize(600, 400))).toBeUndefined();
  });

  it('accepts a width at the limit', () => {
    expect(errorOf(() => checkChartSize(maxWidth, 1))).toBeUndefined();
  });

  it('refuses a width over the limit and names it', () => {
    expectLimit(() => checkChartSize(maxWidth + 1, 1), 'maxWidth', 'width');
    expect((errorOf(() => checkChartSize(maxWidth + 1, 1)) as Error).message).toBe(
      'width: must be 4000 or less (limit maxWidth)',
    );
  });

  it('accepts a height at the limit', () => {
    expect(errorOf(() => checkChartSize(1, maxHeight))).toBeUndefined();
  });

  it('refuses a height over the limit and names it', () => {
    expectLimit(() => checkChartSize(1, maxHeight + 1), 'maxHeight', 'height');
    expect((errorOf(() => checkChartSize(1, maxHeight + 1)) as Error).message).toBe(
      'height: must be 10000 or less (limit maxHeight)',
    );
  });

  it('accepts an area at the limit', () => {
    expect(errorOf(() => checkChartSize(1_200, 10_000))).toBeUndefined();
    expect(errorOf(() => checkChartSize(4_000, 3_000))).toBeUndefined();
  });

  it('refuses an area over the limit and names it', () => {
    expectLimit(() => checkChartSize(1_201, 10_000), 'maxArea');
    expectLimit(() => checkChartSize(4_000, 3_001), 'maxArea');
    expect((errorOf(() => checkChartSize(4_000, 3_001)) as Error).message).toBe(
      'width times height must be 12000000 or less (limit maxArea)',
    );
  });

  it.each([
    [0, 400, 'width'],
    [Number.NaN, 400, 'width'],
    [600, 0, 'height'],
    [600, Number.NaN, 'height'],
  ])('refuses a side that is not 1 or more (%d x %d)', (width, height, field) => {
    expectInvalid(() => checkChartSize(width, height), field);
  });
});

describe('checkDrawnSize', () => {
  it('accepts a canvas at each limit', () => {
    expect(errorOf(() => checkDrawnSize(maxWidth, 3_000))).toBeUndefined();
    expect(errorOf(() => checkDrawnSize(1_200, maxHeight))).toBeUndefined();
  });

  it('refuses a canvas over a limit and names the limit', () => {
    expectLimit(() => checkDrawnSize(maxWidth + 1, 1), 'maxWidth', 'options');
    expectLimit(() => checkDrawnSize(1, maxHeight + 1), 'maxHeight', 'options');
    expectLimit(() => checkDrawnSize(4_000, 3_001), 'maxArea', 'options');
  });

  it('refuses a size that is not a number', () => {
    expectLimit(() => checkDrawnSize(Number.NaN, 400), 'maxWidth', 'options');
    expectLimit(() => checkDrawnSize(600, Number.NaN), 'maxHeight', 'options');
  });
});

describe('drawnSizeOf', () => {
  it('is the requested size when the options set no devicePixelRatio', () => {
    expect(drawnSizeOf(600, 400, {})).toEqual({ width: 600, height: 400 });
    expect(drawnSizeOf(600, 400, { devicePixelRatio: null })).toEqual({ width: 600, height: 400 });
  });

  it('scales both sides by devicePixelRatio', () => {
    expect(drawnSizeOf(600, 400, { devicePixelRatio: 2 })).toEqual({ width: 1200, height: 800 });
    expect(drawnSizeOf(600, 400, { devicePixelRatio: 0.5 })).toEqual({ width: 300, height: 200 });
    expect(drawnSizeOf(600, 400, { devicePixelRatio: 100 })).toEqual({
      width: 60_000,
      height: 40_000,
    });
  });

  it('rounds each scaled side down', () => {
    expect(drawnSizeOf(333, 111, { devicePixelRatio: 1.5 })).toEqual({ width: 499, height: 166 });
  });

  it.each([
    [{ responsive: true }],
    [{ responsive: true, aspectRatio: 0.0001 }],
    [{ responsive: true, maintainAspectRatio: true, aspectRatio: 2 }],
    [{ aspectRatio: 'text' }],
    [{ aspectRatio: 0 }],
    [{ aspectRatio: -2 }],
    [{ maintainAspectRatio: false }],
  ])('does not read the other sizing options (%j)', (options) => {
    expect(drawnSizeOf(600, 400, options)).toEqual({ width: 600, height: 400 });
    expect(drawnSizeOf(600, 400, { ...options, devicePixelRatio: 2 })).toEqual({
      width: 1200,
      height: 800,
    });
  });

  it.each([
    ['text'],
    ['2'],
    [true],
    [false],
    [0],
    [-1],
    [Number.NaN],
    [Number.POSITIVE_INFINITY],
    [[2]],
    [{ value: 2 }],
  ])('refuses a devicePixelRatio of %j and names the field', (value) => {
    const error = errorOf(() => drawnSizeOf(600, 400, { devicePixelRatio: value }));

    expect(error).toBeInstanceOf(ValidationError);
    expect((error as ValidationError).field).toBe('options.devicePixelRatio');
    expect((error as ValidationError).message).toBe(
      'options.devicePixelRatio: must be a number above 0',
    );
  });
});

describe('checkChartData', () => {
  it('returns the chart data it was given', () => {
    const data = { labels: ['a', 'b'], datasets: [{ label: 'Stories', data: [1, 2] }] };

    expect(checkChartData(data)).toBe(data);
  });

  it('accepts chart data without labels or datasets', () => {
    expect(errorOf(() => checkChartData({}))).toBeUndefined();
    expect(errorOf(() => checkChartData({ labels: null, datasets: null }))).toBeUndefined();
    expect(errorOf(() => checkChartData({ datasets: [{ label: 'Stories' }] }))).toBeUndefined();
  });

  it.each([[null], [undefined], ['text'], [5], [[{ data: [1] }]]])(
    'refuses chart data that is not an object (%j)',
    (data) => {
      expectInvalid(() => checkChartData(data), 'data');
    },
  );

  it('accepts labels at the limit', () => {
    expect(errorOf(() => checkChartData({ labels: listOf(maxLabels) }))).toBeUndefined();
  });

  it('refuses labels over the limit and names it', () => {
    const check = () => checkChartData({ labels: listOf(maxLabels + 1) });

    expectLimit(check, 'maxLabels', 'data.labels');
    expect((errorOf(check) as Error).message).toBe(
      'data.labels: must hold 2000 labels or fewer (limit maxLabels)',
    );
  });

  it('accepts datasets at the limit', () => {
    expect(errorOf(() => checkChartData({ datasets: datasetsOf(maxDatasets, 1) }))).toBeUndefined();
  });

  it('refuses datasets over the limit and names it', () => {
    const check = () => checkChartData({ datasets: datasetsOf(maxDatasets + 1, 1) });

    expectLimit(check, 'maxDatasets', 'data.datasets');
    expect((errorOf(check) as Error).message).toBe(
      'data.datasets: must hold 100 datasets or fewer (limit maxDatasets)',
    );
  });

  it('accepts points at the limit, counted over all datasets', () => {
    const inOneDataset = { datasets: datasetsOf(1, maxPoints) };
    const overAllDatasets = { datasets: [...datasetsOf(99, 202), { data: listOf(2) }] };

    expect(errorOf(() => checkChartData(inOneDataset))).toBeUndefined();
    expect(errorOf(() => checkChartData(overAllDatasets))).toBeUndefined();
  });

  it('refuses points over the limit and names it', () => {
    const inOneDataset = () => checkChartData({ datasets: datasetsOf(1, maxPoints + 1) });
    const overAllDatasets = () =>
      checkChartData({ datasets: [...datasetsOf(99, 202), { data: listOf(3) }] });

    expectLimit(inOneDataset, 'maxPoints', 'data.datasets');
    expectLimit(overAllDatasets, 'maxPoints', 'data.datasets');
    expect((errorOf(inOneDataset) as Error).message).toBe(
      'data.datasets: must hold 20000 points or fewer in total (limit maxPoints)',
    );
  });

  it('counts the properties of a data object as points', () => {
    const values = Object.fromEntries(listOf(maxPoints + 1).map((value, index) => [index, value]));

    expect(errorOf(() => checkChartData({ datasets: [{ data: { a: 1, b: 2 } }] }))).toBeUndefined();
    expectLimit(
      () => checkChartData({ datasets: [{ data: values }] }),
      'maxPoints',
      'data.datasets',
    );
  });

  it.each([
    [{ labels: 'text' }, 'data.labels'],
    [{ labels: { length: 3 } }, 'data.labels'],
    [{ datasets: 'text' }, 'data.datasets'],
    [{ datasets: { length: 3 } }, 'data.datasets'],
    [{ datasets: [{ data: [1] }, null] }, 'data.datasets[1]'],
    [{ datasets: ['text'] }, 'data.datasets[0]'],
    [{ datasets: [{ data: 'text' }] }, 'data.datasets[0].data'],
    [{ datasets: [{ data: [1] }, { data: 5 }] }, 'data.datasets[1].data'],
  ])('refuses chart data of another shape (%j)', (data, field) => {
    expectInvalid(() => checkChartData(data), field);
  });
});
