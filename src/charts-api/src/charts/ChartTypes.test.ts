import { describe, expect, it } from 'vitest';

import { ChartTypes } from './ChartTypes';

describe('ChartTypes', () => {
  it('names each chart type by its Chart.js type', () => {
    for (const [key, value] of Object.entries(ChartTypes)) {
      expect(value).toBe(key);
    }
  });
});
