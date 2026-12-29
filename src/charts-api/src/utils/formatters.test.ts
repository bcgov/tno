import { describe, expect, it } from 'vitest';

import {
  collapseWhitespace,
  DataLabelFormatter,
  formatterField,
  formatterNames,
  resolveFormatter,
  ValidationError,
} from './formatters';

/** The formatter texts that chart templates and report sections hold. */
const percentOfDatasetTotalText =
  "(value, ctx) => { const datapoints = ctx.chart.data.datasets[0].data; const total = datapoints.reduce((total, datapoint) => total + datapoint, 0); const percentage = value / total * 100; return percentage.toFixed(2) + '%'; }";
const hideNonPositiveText = "(value) => { return value > 0 ? value : ''; }";
const percentSuffixText = "(value) => value + '%'";
const identityText = '(value) => value';

const values = [30, 0, -10, null, 60];
const otherValues = [1, 3];
const context = { chart: { data: { datasets: [{ data: values }, { data: otherValues }] } } };

const labelsOf = (formatter: DataLabelFormatter | undefined, data: unknown[] = values) =>
  data.map((value) => formatter!(value, context));

const validationErrorOf = (action: () => unknown) => {
  try {
    action();
  } catch (error) {
    if (error instanceof ValidationError) return error;
    throw error;
  }
  throw new Error('No validation error was raised');
};

describe('known formatter texts', () => {
  it.each([
    [
      'percentOfDatasetTotal',
      percentOfDatasetTotalText,
      ['37.50%', '0.00%', '-12.50%', '0.00%', '75.00%'],
    ],
    ['hideNonPositive', hideNonPositiveText, [30, '', '', '', 60]],
    ['percentSuffix', percentSuffixText, ['30%', '0%', '-10%', 'null%', '60%']],
    ['identity', identityText, [30, 0, -10, null, 60]],
  ])('the %s text labels each value as its definition does', (name, text, labels) => {
    expect(labelsOf(resolveFormatter(text))).toEqual(labels);
    expect(labelsOf(resolveFormatter({ name }))).toEqual(labels);
  });

  it('matches a text whose whitespace outside quoted text differs', () => {
    const text = "  (value)   =>\n\t{ return value > 0\n ? value : ''; }\n";

    expect(labelsOf(resolveFormatter(text))).toEqual([30, '', '', '', 60]);
  });

  it('keeps whitespace inside quoted text when comparing', () => {
    const error = validationErrorOf(() => resolveFormatter("(value) => value + ' %'"));

    expect(error.field).toBe('options.plugins.datalabels.formatter');
  });
});

describe('collapseWhitespace', () => {
  it.each([
    ['a   b\n\tc', 'a b c'],
    ['  a b  ', 'a b'],
    ["a  '  b  '  c", "a '  b  ' c"],
    ['a  "  b  "  c', 'a "  b  " c'],
    ['a  `  b  `  c', 'a `  b  ` c'],
    ["'a\\'  b'  c", "'a\\'  b' c"],
    ["a  'b  c", "a 'b  c"],
    ['', ''],
  ])('normalises %j to %j', (text, expected) => {
    expect(collapseWhitespace(text)).toBe(expected);
  });
});

describe('named formatters', () => {
  it('lists the names of the registry', () => {
    expect(formatterNames).toEqual([
      'percentOfDatasetTotal',
      'hideNonPositive',
      'percentSuffix',
      'identity',
    ]);
  });

  it('percentOfDatasetTotal uses the dataset and the decimals it is given', () => {
    const formatter = resolveFormatter({
      name: 'percentOfDatasetTotal',
      datasetIndex: 1,
      decimals: 0,
    });

    expect(labelsOf(formatter, otherValues)).toEqual(['25%', '75%']);
  });

  it.each([0, 6])('percentOfDatasetTotal accepts %i decimals', (decimals) => {
    const formatter = resolveFormatter({ name: 'percentOfDatasetTotal', decimals });

    expect(labelsOf(formatter, [30])).toEqual([(37.5).toFixed(decimals) + '%']);
  });

  it('percentOfDatasetTotal of a zero total is not a number or is infinite', () => {
    const formatter = resolveFormatter({ name: 'percentOfDatasetTotal' })!;
    const zeroTotal = { chart: { data: { datasets: [{ data: [0, 5, -5, null] }] } } };

    expect([0, 5, -5, null].map((value) => formatter(value, zeroTotal))).toEqual([
      'NaN%',
      'Infinity%',
      '-Infinity%',
      'NaN%',
    ]);
  });

  it('percentOfDatasetTotal counts a null value as zero', () => {
    const formatter = resolveFormatter({ name: 'percentOfDatasetTotal' })!;
    const withNull = { chart: { data: { datasets: [{ data: [1, null, 3] }] } } };

    expect([1, null, 3].map((value) => formatter(value, withNull))).toEqual([
      '25.00%',
      '0.00%',
      '75.00%',
    ]);
  });

  it.each([
    ['a dataset that does not exist', { chart: { data: { datasets: [{ data: [1] }] } } }],
    ['a dataset without a list of values', { chart: { data: { datasets: [{}, {}, {}, {}] } } }],
    ['a chart without datasets', {}],
  ])('percentOfDatasetTotal of %s has a total of zero', (_, chartContext) => {
    const formatter = resolveFormatter({ name: 'percentOfDatasetTotal', datasetIndex: 3 })!;

    expect(formatter(5, chartContext)).toBe('Infinity%');
  });
});

describe('formatter validation', () => {
  it.each([[undefined], [null], [''], ['  \n']])('%j is no formatter', (value) => {
    expect(resolveFormatter(value)).toBeUndefined();
  });

  it.each([['(value) => value + 1'], ['identity'], ['value'], ['(value) => value;']])(
    'UnrecognisedFormatter_IsRejected: the text %j',
    (text) => {
      const error = validationErrorOf(() => resolveFormatter(text));

      expect(error.status).toBe(400);
      expect(error.field).toBe(formatterField);
      expect(error.field).toBe('options.plugins.datalabels.formatter');
      expect(error.message).toContain('options.plugins.datalabels.formatter: ');
    },
  );

  it('does not repeat the text it rejects', () => {
    const error = validationErrorOf(() => resolveFormatter('(value) => value + 1'));

    expect(error.message).not.toContain('value + 1');
  });

  it.each([['currency'], ['Identity'], ['toString'], [''], [42], [null], [undefined]])(
    'UnrecognisedFormatter_IsRejected: the name %j',
    (name) => {
      const error = validationErrorOf(() => resolveFormatter({ name }));

      expect(error.status).toBe(400);
      expect(error.field).toBe('options.plugins.datalabels.formatter.name');
      expect(error.message).toContain(
        'percentOfDatasetTotal, hideNonPositive, percentSuffix, identity',
      );
    },
  );

  it.each([[42], [true], [['identity']]])('a value of %j is rejected', (value) => {
    const error = validationErrorOf(() => resolveFormatter(value));

    expect(error.field).toBe('options.plugins.datalabels.formatter');
  });

  it.each([[-1], [7], [1.5], ['2'], [null], [Number.NaN]])(
    'decimals of %j is rejected',
    (decimals) => {
      const error = validationErrorOf(() =>
        resolveFormatter({ name: 'percentOfDatasetTotal', decimals }),
      );

      expect(error.field).toBe('options.plugins.datalabels.formatter.decimals');
      expect(error.message).toContain('a whole number from 0 to 6');
    },
  );

  it.each([[-1], [0.5], ['0'], [null], [Number.POSITIVE_INFINITY]])(
    'datasetIndex of %j is rejected',
    (datasetIndex) => {
      const error = validationErrorOf(() =>
        resolveFormatter({ name: 'percentOfDatasetTotal', datasetIndex }),
      );

      expect(error.field).toBe('options.plugins.datalabels.formatter.datasetIndex');
      expect(error.message).toContain('a whole number of 0 or more');
    },
  );

  it.each([
    [{ name: 'percentOfDatasetTotal', decimal: 1 }, 'datasetIndex, decimals'],
    [{ name: 'identity', decimals: 1 }, 'takes no parameters'],
  ])('a parameter the formatter does not take is rejected: %j', (value, expected) => {
    const error = validationErrorOf(() => resolveFormatter(value));

    expect(error.field).toBe('options.plugins.datalabels.formatter');
    expect(error.message).toContain(expected);
  });

  it('names the field it is given', () => {
    const error = validationErrorOf(() => resolveFormatter({ name: 'currency' }, 'chart.labels'));

    expect(error.field).toBe('chart.labels.name');
    expect(error.name).toBe('ValidationError');
    expect(error).toBeInstanceOf(Error);
  });
});
