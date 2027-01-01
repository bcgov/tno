import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  expandDatasetColors,
  expandSentimentColors,
  isValidColor,
  parseSentimentColors,
  sentimentMarkerPrefix,
} from './colors';
import { removeUnsetColors } from './data';

/**
 * The JSON fragment of the sentiment colour script that stored chart data may hold, as the colour
 * helper of the API wrote it for a palette.
 */
const sentimentScriptFragment = (positive: string, neutral: string, negative: string) =>
  '"(ctx,options) => {{ ' +
  'const index = ctx.dataIndex; ' +
  'const value = ctx.dataset.data[index]; ' +
  `if (typeof value === 'number') return value === null ? null : value > 0 ? '${positive}' : value === 0 ? '${neutral}' : '${negative}'; ` +
  '}}"';

const sentimentScript = (positive: string, neutral: string, negative: string): string =>
  JSON.parse(sentimentScriptFragment(positive, neutral, negative));

const palette = { positive: 'green', neutral: 'gold', negative: 'red' };

afterEach(() => {
  vi.restoreAllMocks();
});

describe('isValidColor', () => {
  it.each([
    'green',
    'Gold',
    'transparent',
    'a',
    'a'.repeat(30),
    '#fff',
    '#FFFF',
    '#00ff00',
    '#00ff0080',
    'fff',
    'rgb(0, 128, 0)',
    'rgba(54, 162, 235, 0.5)',
    'rgb(0 128 0 / 50%)',
    'hsl(120, 100%, 25%)',
    'hsla(120, 100%, 25%, 0.3)',
    'rgb()',
    `rgb(${'1'.repeat(59)})`,
  ])('%j is a colour', (color) => {
    expect(isValidColor(color)).toBe(true);
  });

  it.each([
    '',
    ' green',
    'green ',
    'green\n',
    'dark-green',
    'a'.repeat(31),
    '#ff',
    '#fffffffff',
    '#ggg',
    'RGB(0, 128, 0)',
    'Rgba(0, 0, 0, 1)',
    'hsl(120deg, 100%, 25%)',
    'hsl(-120, 100%, 25%)',
    'rgb(0,\t128, 0)',
    'rgb(0, 128, 0',
    'rgb(0, 128, 0) ',
    'hwb(120 0% 50%)',
    'var(--colour)',
    `rgb(${'1'.repeat(60)})`,
    'green|gold',
    null,
    undefined,
    0,
    ['green'],
  ])('%j is not a colour', (color) => {
    expect(isValidColor(color)).toBe(false);
  });
});

describe('parseSentimentColors', () => {
  it('reads the palette of a sentiment marker', () => {
    expect(parseSentimentColors('mmi:sentiment:v1|green|gold|red')).toEqual(palette);
    expect(
      parseSentimentColors(`${sentimentMarkerPrefix}#0f0|rgb(255, 215, 0)|hsl(0, 100%, 50%)`),
    ).toEqual({ positive: '#0f0', neutral: 'rgb(255, 215, 0)', negative: 'hsl(0, 100%, 50%)' });
  });

  it('reads the palette of the sentiment colour script text', () => {
    expect(parseSentimentColors(sentimentScript('green', 'gold', 'red'))).toEqual(palette);
    expect(
      parseSentimentColors(sentimentScript('#0f0', 'rgb(255, 215, 0)', 'hsl(0, 100%, 50%)')),
    ).toEqual({ positive: '#0f0', neutral: 'rgb(255, 215, 0)', negative: 'hsl(0, 100%, 50%)' });
  });

  it('the script fragment is the text the colour helper wrote', () => {
    expect(sentimentScriptFragment('green', 'gold', 'red')).toBe(
      `"(ctx,options) => {{ const index = ctx.dataIndex; const value = ctx.dataset.data[index]; if (typeof value === 'number') return value === null ? null : value > 0 ? 'green' : value === 0 ? 'gold' : 'red'; }}"`,
    );
  });

  it.each([
    'mmi:sentiment:v1|green|gold',
    'mmi:sentiment:v1|green|gold|red|blue',
    'mmi:sentiment:v1|green||red',
    'mmi:sentiment:v1|green|gold|dark-red',
    'mmi:sentiment:v1|green|gold|red\n',
    ' mmi:sentiment:v1|green|gold|red',
    'mmi:sentiment:v2|green|gold|red',
    'MMI:SENTIMENT:V1|green|gold|red',
    'mmi:sentiment:v1|',
    '',
  ])('%j is not a sentiment marker', (text) => {
    expect(parseSentimentColors(text)).toBeUndefined();
  });

  it.each([
    ['surrounding whitespace', ` ${sentimentScript('green', 'gold', 'red')}`],
    ['a trailing new line', `${sentimentScript('green', 'gold', 'red')}\n`],
    [
      'other spacing',
      sentimentScript('green', 'gold', 'red').replace('(ctx,options)', '(ctx, options)'),
    ],
    ['text after it', `${sentimentScript('green', 'gold', 'red')} `],
    [
      'single braces',
      sentimentScript('green', 'gold', 'red').replace('{{', '{').replace('}}', '}'),
    ],
    ['a colour that is not valid', sentimentScript('green', 'dark-gold', 'red')],
    ['an empty colour', sentimentScript('green', '', 'red')],
    ['a colour over 64 characters', sentimentScript('green', 'gold', `rgb(${'1'.repeat(60)})`)],
  ])('the script text with %s is not read', (_, text) => {
    expect(parseSentimentColors(text)).toBeUndefined();
  });

  it.each([[null], [undefined], [42], [['green', 'gold', 'red']]])('%j is not read', (value) => {
    expect(parseSentimentColors(value)).toBeUndefined();
  });
});

describe('expandSentimentColors', () => {
  it('gives each value the colour of its sentiment', () => {
    expect(expandSentimentColors(palette, [2, 0.5, 0, -0, -1, null])).toEqual([
      'green',
      'green',
      'gold',
      'gold',
      'red',
      'gold',
    ]);
  });

  it('gives a value that is not a number the neutral colour', () => {
    expect(expandSentimentColors(palette, ['2', true, [1], { x: 1, y: 2 }, undefined])).toEqual([
      'gold',
      'gold',
      'gold',
      'gold',
      'gold',
    ]);
  });

  it.each([[undefined], [null], [{}], ['12']])('gives no colours for values of %j', (values) => {
    expect(expandSentimentColors(palette, values)).toEqual([]);
  });
});

describe('expandDatasetColors', () => {
  it('gives the same colours for a marker and for the script text', () => {
    const data = [3, 0, -2, null];
    const fromMarker = expandDatasetColors({
      datasets: [
        {
          data,
          backgroundColor: 'mmi:sentiment:v1|green|gold|red',
          borderColor: 'mmi:sentiment:v1|#0f0|#ff0|#f00',
        },
      ],
    });
    const fromScript = expandDatasetColors({
      datasets: [
        {
          data,
          backgroundColor: sentimentScript('green', 'gold', 'red'),
          borderColor: sentimentScript('#0f0', '#ff0', '#f00'),
        },
      ],
    });

    expect(fromMarker.datasets[0].backgroundColor).toEqual(['green', 'gold', 'red', 'gold']);
    expect(fromMarker.datasets[0].borderColor).toEqual(['#0f0', '#ff0', '#f00', '#ff0']);
    expect(fromScript).toEqual(fromMarker);
  });

  it('expands each dataset against its own values', () => {
    const marker = 'mmi:sentiment:v1|green|gold|red';
    const result = expandDatasetColors({
      datasets: [
        { data: [1, -1], backgroundColor: marker },
        { data: [-1, 0, 1], backgroundColor: marker },
      ],
    });

    expect(result.datasets[0].backgroundColor).toEqual(['green', 'red']);
    expect(result.datasets[1].backgroundColor).toEqual(['red', 'gold', 'green']);
  });

  it('keeps a list of colours, a valid colour and a value that is not text', () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    const datasets = [
      {
        data: [1, 2],
        backgroundColor: ['green', 'not a colour'],
        borderColor: 'rgba(0, 0, 0, 0.1)',
      },
      { data: [1, 2], backgroundColor: '#4bc0c0', borderColor: null },
      { data: [1, 2], borderColor: 5, label: 'mmi:sentiment:v1|green|gold|red' },
    ];

    const result = expandDatasetColors({ datasets: structuredClone(datasets), labels: ['a', 'b'] });

    expect(result).toEqual({ datasets, labels: ['a', 'b'] });
    expect(warn).not.toHaveBeenCalled();
  });

  it('removes any other text and logs where it was', () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    const result = expandDatasetColors({
      datasets: [
        { data: [1], backgroundColor: 'green', borderColor: 'green' },
        {
          data: [1],
          backgroundColor: 'mmi:sentiment:v1|green|gold',
          borderColor: 'dark-green',
          hoverBackgroundColor: 'dark-green',
        },
      ],
    });

    expect(result.datasets[1]).toEqual({ data: [1], hoverBackgroundColor: 'dark-green' });
    expect(result.datasets[0]).toEqual({
      data: [1],
      backgroundColor: 'green',
      borderColor: 'green',
    });
    expect(warn.mock.calls.map(([message]) => message)).toEqual([
      'Removed datasets[1].backgroundColor: the text is not a colour or a sentiment marker',
      'Removed datasets[1].borderColor: the text is not a colour or a sentiment marker',
    ]);
  });

  it('leaves a dataset without values with no colour once unset colours are removed', () => {
    const result = removeUnsetColors(
      expandDatasetColors({
        datasets: [{ backgroundColor: 'mmi:sentiment:v1|green|gold|red', borderColor: null }],
      }),
    );

    expect(result.datasets[0]).toEqual({});
  });

  it.each([[undefined], [null], [{}], [{ datasets: null }], [{ datasets: 'green' }]])(
    'returns %j as it is',
    (data) => {
      expect(expandDatasetColors(data as any)).toEqual(data);
    },
  );

  it('skips a dataset that is not an object', () => {
    const data = { datasets: [null, 'green', 5] };

    expect(expandDatasetColors(structuredClone(data))).toEqual(data);
  });
});
