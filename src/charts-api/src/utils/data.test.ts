import { describe, expect, it } from 'vitest';

import {
  convertBase64ConfigToChartJsConfig,
  convertBase64ToJson,
  convertChartJsConfigToBase64String,
  removeUnsetColors,
} from './data';
import { ValidationError } from './formatters';

const toBase64 = (value: object) => Buffer.from(JSON.stringify(value), 'utf8').toString('base64');

describe('convertBase64ToJson', () => {
  it('decodes the text as UTF-8', () => {
    const data = { labels: ['Montréal', 'Québec', 'Haida Gwaii – X̱aayda', '日本'] };

    expect(convertBase64ToJson(toBase64(data))).toEqual(data);
    expect(convertBase64ToJson(convertChartJsConfigToBase64String(data))).toEqual(data);
  });
});

describe('convertBase64ConfigToChartJsConfig', () => {
  it('keeps an accented title', () => {
    const options = { plugins: { title: { display: true, text: 'Médias à Montréal – été' } } };

    const result = convertBase64ConfigToChartJsConfig(toBase64(options));

    expect(result.plugins.title).toEqual({ display: true, text: 'Médias à Montréal – été' });
  });

  it('applies the option defaults', () => {
    const result = convertBase64ConfigToChartJsConfig(toBase64({}));

    expect(result.plugins.legend.title.display).toBe(false);
    expect(result.plugins.datalabels.labels.title.display).toBe(false);
  });

  it('resolves the data label formatter', () => {
    const options = { plugins: { datalabels: { formatter: { name: 'percentSuffix' } } } };

    const result = convertBase64ConfigToChartJsConfig(toBase64(options));

    expect(result.plugins.datalabels.formatter(12, {})).toBe('12%');
  });

  it('UnrecognisedFormatter_IsRejected', () => {
    const options = { plugins: { datalabels: { formatter: '(value) => value + 1' } } };

    expect(() => convertBase64ConfigToChartJsConfig(toBase64(options))).toThrow(ValidationError);
  });
});

describe('removeUnsetColors', () => {
  it('removes a colour that is null or an empty list', () => {
    const result = removeUnsetColors({
      datasets: [
        { data: [1], backgroundColor: null, borderColor: [] },
        { data: [1], backgroundColor: ['green'], borderColor: 'green' },
      ],
    });

    expect(result.datasets).toEqual([
      { data: [1] },
      { data: [1], backgroundColor: ['green'], borderColor: 'green' },
    ]);
  });
});
