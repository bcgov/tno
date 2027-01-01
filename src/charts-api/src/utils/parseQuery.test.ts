import { Request } from 'express';
import { describe, expect, it } from 'vitest';

import { ValidationError } from './formatters';
import { getInt, getString } from './parseQuery';

const requestOf = (query: Record<string, unknown>) => ({ query }) as unknown as Request;

const errorOf = (read: () => unknown) => {
  try {
    read();
  } catch (error) {
    return error;
  }
  return undefined;
};

describe('getString', () => {
  it('returns the text of the parameter', () => {
    expect(getString(requestOf({ options: 'e30=' }), 'options')).toBe('e30=');
    expect(getString(requestOf({ options: '' }), 'options')).toBe('');
  });

  it('returns undefined when the parameter is not given', () => {
    expect(getString(requestOf({}), 'options')).toBeUndefined();
  });

  it.each([[['a', 'b']], [{ a: 'b' }]])(
    'refuses a parameter that is not one text value (%j)',
    (value) => {
      const error = errorOf(() => getString(requestOf({ options: value }), 'options'));

      expect(error).toBeInstanceOf(ValidationError);
      expect((error as ValidationError).field).toBe('options');
      expect((error as ValidationError).message).toBe('options: must be given once');
    },
  );
});

describe('getInt', () => {
  it.each([
    ['600', 600],
    ['0', 0],
    ['0400', 400],
    ['4001', 4001],
  ])('reads the whole number %s', (text, value) => {
    expect(getInt(requestOf({ width: text }), 'width')).toBe(value);
  });

  it('returns undefined when the parameter is not given', () => {
    expect(getInt(requestOf({}), 'width')).toBeUndefined();
  });

  it.each([[''], [' 600'], ['600px'], ['6e2'], ['-600'], ['+600'], ['600.5'], ['0x10'], ['wide']])(
    'refuses %j, which is not written in digits only',
    (text) => {
      const error = errorOf(() => getInt(requestOf({ width: text }), 'width'));

      expect(error).toBeInstanceOf(ValidationError);
      expect((error as ValidationError).field).toBe('width');
      expect((error as ValidationError).message).toBe('width: must be a whole number');
    },
  );

  it('refuses a parameter that is given more than once', () => {
    const error = errorOf(() => getInt(requestOf({ width: ['600', '700'] }), 'width'));

    expect(error).toBeInstanceOf(ValidationError);
    expect((error as ValidationError).field).toBe('width');
  });
});
