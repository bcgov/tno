import { describe, expect, it } from 'vitest';

import { applyChartJsOptions } from './applyChartJsOptions';
import { ValidationError } from './formatters';

describe('applyChartJsOptions', () => {
  it('adds the plugin defaults', () => {
    expect(applyChartJsOptions({ indexAxis: 'y' })).toEqual({
      indexAxis: 'y',
      plugins: {
        datalabels: { labels: { title: { display: false } } },
        legend: { labels: {}, title: { display: false } },
        title: { display: false },
        subtitle: { display: false },
      },
    });
  });

  it('keeps the options it is given', () => {
    const result = applyChartJsOptions({
      plugins: {
        datalabels: { anchor: 'center', labels: { title: { display: true } } },
        title: { display: true, text: 'Coverage' },
      },
    });

    expect(result.plugins.datalabels.anchor).toBe('center');
    expect(result.plugins.datalabels.labels.title.display).toBe(true);
    expect(result.plugins.title).toEqual({ display: true, text: 'Coverage' });
  });

  it.each([
    [{ name: 'percentSuffix' }, '5%'],
    ["(value) => value + '%'", '5%'],
    [{ name: 'hideNonPositive' }, 5],
    ["(value) => { return value > 0 ? value : ''; }", 5],
    [{ name: 'identity' }, 5],
    ['(value) => value', 5],
  ])('replaces the formatter %j with its function', (formatter, label) => {
    const result = applyChartJsOptions({ plugins: { datalabels: { formatter } } });

    expect(result.plugins.datalabels.formatter(5, {})).toBe(label);
  });

  it('applies the parameters of a named formatter', () => {
    const result = applyChartJsOptions({
      plugins: {
        datalabels: { formatter: { name: 'percentOfDatasetTotal', datasetIndex: 1, decimals: 1 } },
      },
    });
    const context = { chart: { data: { datasets: [{ data: [100] }, { data: [1, 2] }] } } };

    expect(result.plugins.datalabels.formatter(1, context)).toBe('33.3%');
  });

  it.each([[undefined], [null], [''], [0], [false]])(
    'leaves a formatter of %j as it is',
    (formatter) => {
      const result = applyChartJsOptions({ plugins: { datalabels: { formatter } } });

      expect(result.plugins.datalabels.formatter).toBe(formatter);
    },
  );

  it('gives a blank formatter text no formatter', () => {
    const result = applyChartJsOptions({ plugins: { datalabels: { formatter: ' \n' } } });

    expect(result.plugins.datalabels.formatter).toBeUndefined();
  });

  it('reads the formatter at plugins.datalabels.formatter only', () => {
    const text = "(value) => value + '%'";
    const result = applyChartJsOptions({
      formatter: text,
      plugins: {
        formatter: text,
        datalabels: { labels: { formatter: text, title: { formatter: text } } },
        tooltip: { formatter: text },
      },
    });

    expect(result.formatter).toBe(text);
    expect(result.plugins.formatter).toBe(text);
    expect(result.plugins.datalabels.formatter).toBeUndefined();
    expect(result.plugins.datalabels.labels.formatter).toBe(text);
    expect(result.plugins.datalabels.labels.title.formatter).toBe(text);
    expect(result.plugins.tooltip.formatter).toBe(text);
  });

  it('keeps data label options of false, without defaults or a formatter', () => {
    const result = applyChartJsOptions({ plugins: { datalabels: false } });

    expect(result.plugins).toEqual({
      datalabels: false,
      legend: { labels: {}, title: { display: false } },
      title: { display: false },
      subtitle: { display: false },
    });
  });

  it.each([[null], [true], [0], [5], ['text'], [[]], [[{ display: true }]]])(
    'refuses data label options of %j and names the field',
    (datalabels) => {
      let error: unknown;
      try {
        applyChartJsOptions({ plugins: { datalabels } });
      } catch (ex) {
        error = ex;
      }

      expect(error).toBeInstanceOf(ValidationError);
      expect((error as ValidationError).field).toBe('options.plugins.datalabels');
      expect((error as ValidationError).message).toBe(
        'options.plugins.datalabels: must be an object, or false for no data labels',
      );
    },
  );

  it.each([[null], [false], [true], [0], [5], ['text'], [[]]])(
    'refuses plugin options of %j and names the field',
    (plugins) => {
      let error: unknown;
      try {
        applyChartJsOptions({ plugins });
      } catch (ex) {
        error = ex;
      }

      expect(error).toBeInstanceOf(ValidationError);
      expect((error as ValidationError).field).toBe('options.plugins');
      expect((error as ValidationError).message).toBe('options.plugins: must be an object');
    },
  );

  it.each([['(value) => value + 1'], [{ name: 'currency' }], [42]])(
    'UnrecognisedFormatter_IsRejected: %j',
    (formatter) => {
      expect(() => applyChartJsOptions({ plugins: { datalabels: { formatter } } })).toThrow(
        ValidationError,
      );
    },
  );
});
