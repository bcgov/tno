import { describe, expect, it } from 'vitest';

import { normalizeChartData } from '@/subscriber/features/my-reports/edit/settings/template/utils/normalizeChartData';

describe('normalizeChartData', () => {
  it('replaces the sentiment colour function with a colour for each value', () => {
    const result = normalizeChartData(
      {
        labels: ['a', 'b', 'c', 'd'],
        datasets: [
          {
            label: 'Average Sentiment',
            data: [1, 0, -1, null],
            backgroundColor: '(ctx,options) => {{ }}' as any,
            borderColor: '(ctx,options) => {{ }}' as any,
          },
        ],
      },
      { datasetColors: ['#0f0', '#ff0', '#f00'] } as any,
    );
    expect(result.datasets[0].backgroundColor).toEqual(['#0f0', '#ff0', '#f00', '#ff0']);
    expect(result.datasets[0].borderColor).toEqual(['#0f0', '#ff0', '#f00', '#ff0']);
  });

  it('keeps colour arrays, and removes a null so the chart picks its default', () => {
    const result = normalizeChartData({
      labels: ['a'],
      datasets: [{ label: 'x', data: [1], backgroundColor: ['#123'], borderColor: null as any }],
    });
    expect(result.datasets[0].backgroundColor).toEqual(['#123']);
    expect(result.datasets[0].borderColor).toBeUndefined();
  });

  const chart = (backgroundColor: any, borderColor: any = undefined) => ({
    labels: ['a', 'b', 'c', 'd'],
    datasets: [{ label: 'x', data: [2, 0, -1, null], backgroundColor, borderColor }],
  });

  it('reads the palette from a sentiment marker', () => {
    const result = normalizeChartData(chart('mmi:sentiment:v1|blue|grey|orange'));
    expect(result.datasets[0].backgroundColor).toEqual(['blue', 'grey', 'orange', 'grey']);
  });

  it('reads background and border markers separately', () => {
    const result = normalizeChartData(
      chart('mmi:sentiment:v1|blue|grey|orange', 'mmi:sentiment:v1|#00f|#888|#f80'),
    );
    expect(result.datasets[0].backgroundColor).toEqual(['blue', 'grey', 'orange', 'grey']);
    expect(result.datasets[0].borderColor).toEqual(['#00f', '#888', '#f80', '#888']);
  });

  it('uses the settings palette when a marker does not have three colours', () => {
    const result = normalizeChartData(chart('mmi:sentiment:v1|blue|grey'), {
      datasetColors: ['#0f0', '#ff0', '#f00'],
    } as any);
    expect(result.datasets[0].backgroundColor).toEqual(['#0f0', '#ff0', '#f00', '#ff0']);
  });

  it('uses the settings palette, or green, gold and red, for other strings', () => {
    const withSettings = normalizeChartData(chart('(ctx) => {}'), {
      datasetColors: ['#0f0', '#ff0', '#f00'],
    } as any);
    expect(withSettings.datasets[0].backgroundColor).toEqual(['#0f0', '#ff0', '#f00', '#ff0']);
    const withDefaults = normalizeChartData(chart('(ctx) => {}'));
    expect(withDefaults.datasets[0].backgroundColor).toEqual(['green', 'gold', 'red', 'gold']);
  });

  it('keeps an array colour and leaves an undefined colour undefined', () => {
    const result = normalizeChartData(chart(['#123', '#456'], undefined));
    expect(result.datasets[0].backgroundColor).toEqual(['#123', '#456']);
    expect(result.datasets[0].borderColor).toBeUndefined();
  });

  it('gives the neutral colour to a numeric string, a boolean and null', () => {
    const result = normalizeChartData({
      labels: ['a', 'b', 'c', 'd'],
      datasets: [
        {
          label: 'x',
          data: ['2', true, null, 1] as any,
          backgroundColor: 'mmi:sentiment:v1|blue|grey|orange' as any,
        },
      ],
    });
    expect(result.datasets[0].backgroundColor).toEqual(['grey', 'grey', 'grey', 'blue']);
  });
});
