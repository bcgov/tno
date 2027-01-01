import { Request, Response } from 'express';
import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  callerKeyHeader,
  callerKeyVariable,
  checkCallerKey,
  minCallerKeyLength,
  requireCallerKey,
} from './callerKey';

const key = 'k'.repeat(minCallerKeyLength);

/** Run the middleware for a request with these headers and report what it did. */
const run = (headers: Record<string, string>, configured = key) => {
  const lowerCased = Object.fromEntries(
    Object.entries(headers).map(([name, value]) => [name.toLowerCase(), value]),
  );
  const req = { get: (name: string) => lowerCased[name.toLowerCase()] } as unknown as Request;
  const answer: { status?: number; body?: unknown } = {};
  const res = {
    status(status: number) {
      answer.status = status;
      return this;
    },
    json(body: unknown) {
      answer.body = body;
      return this;
    },
  } as unknown as Response;
  const next = vi.fn();

  requireCallerKey(configured)(req, res, next);
  return { answer, next };
};

afterEach(() => {
  vi.restoreAllMocks();
});

describe('the caller key contract', () => {
  it('uses the agreed header, variable and length', () => {
    expect(callerKeyHeader).toBe('X-Charts-Key');
    expect(callerKeyVariable).toBe('CHARTS_API_KEY');
    expect(minCallerKeyLength).toBe(32);
  });
});

describe('checkCallerKey', () => {
  it('returns a key of the shortest length', () => {
    expect(checkCallerKey(key)).toBe(key);
  });

  it('returns a longer key', () => {
    expect(checkCallerKey(`${key}-and-more`)).toBe(`${key}-and-more`);
  });

  it.each([
    ['a line break after it', `${key}\n`],
    ['a line break in the Windows form after it', `${key}\r\n`],
    ['spaces around it', `  ${key}\t`],
  ])('returns the key without the whitespace when it has %s', (_, value) => {
    expect(checkCallerKey(value)).toBe(key);
  });

  it.each([[undefined], [''], [' '], ['\n']])('refuses a key that is not set (%j)', (value) => {
    expect(() => checkCallerKey(value)).toThrow('CHARTS_API_KEY is not set.');
  });

  it('refuses a key that is too short, without repeating it', () => {
    const short = 'short-value-of-31-characters-ab';
    expect(short).toHaveLength(minCallerKeyLength - 1);

    let message = '';
    try {
      checkCallerKey(short);
    } catch (error) {
      message = (error as Error).message;
    }

    expect(message).toBe('CHARTS_API_KEY must be at least 32 characters.');
    expect(message).not.toContain(short);
  });

  it('does not count the whitespace around a key towards its length', () => {
    const padded = `${'k'.repeat(minCallerKeyLength - 1)}\n`;
    expect(padded).toHaveLength(minCallerKeyLength);

    expect(() => checkCallerKey(padded)).toThrow('at least 32 characters');
  });
});

describe('requireCallerKey', () => {
  it('refuses to be created without a usable key', () => {
    expect(() => requireCallerKey(undefined)).toThrow('CHARTS_API_KEY is not set.');
    expect(() => requireCallerKey('')).toThrow('CHARTS_API_KEY is not set.');
    expect(() => requireCallerKey('too-short')).toThrow('at least 32 characters');
  });

  it('lets a request with the key through', () => {
    const { answer, next } = run({ [callerKeyHeader]: key });

    expect(next).toHaveBeenCalledTimes(1);
    expect(next).toHaveBeenCalledWith();
    expect(answer).toEqual({});
  });

  it('reads the header name in any case', () => {
    const { next } = run({ 'x-charts-key': key });

    expect(next).toHaveBeenCalledTimes(1);
  });

  it.each([
    ['a space after it', `${key} `],
    ['whitespace around it', ` \t${key} `],
  ])('lets a request through when the header holds the key with %s', (_, supplied) => {
    const { answer, next } = run({ [callerKeyHeader]: supplied });

    expect(next).toHaveBeenCalledTimes(1);
    expect(answer).toEqual({});
  });

  it.each([
    ['a line break after it', `${key}\n`],
    ['a line break in the Windows form after it', `${key}\r\n`],
    ['spaces around it', ` ${key} `],
  ])('accepts the key when the configured value has %s', (_, configured) => {
    const { answer, next } = run({ [callerKeyHeader]: key }, configured);

    expect(next).toHaveBeenCalledTimes(1);
    expect(answer).toEqual({});
  });

  it('answers 401 when the header is missing', () => {
    const { answer, next } = run({});

    expect(answer).toEqual({ status: 401, body: { error: 'unauthorized' } });
    expect(next).not.toHaveBeenCalled();
  });

  it.each([
    ['another value of the same length', 'x'.repeat(minCallerKeyLength)],
    ['the start of the key', key.slice(0, -1)],
    ['the key with more after it', `${key}k`],
    ['the key in another case', key.toUpperCase()],
    ['the key with a space inside it', `${key.slice(0, 5)} ${key.slice(5)}`],
    ['an empty value', ''],
    ['whitespace only', '  '],
  ])('answers 401 for %s', (_, supplied) => {
    const { answer, next } = run({ [callerKeyHeader]: supplied });

    expect(answer).toEqual({ status: 401, body: { error: 'unauthorized' } });
    expect(next).not.toHaveBeenCalled();
  });

  it('writes nothing to the log, for a request it lets through or one it refuses', () => {
    const methods = ['log', 'info', 'warn', 'error', 'debug'] as const;
    const spies = methods.map((method) => vi.spyOn(console, method).mockImplementation(() => {}));

    run({ [callerKeyHeader]: key });
    run({ [callerKeyHeader]: 'x'.repeat(minCallerKeyLength) });
    run({});

    for (const spy of spies) expect(spy).not.toHaveBeenCalled();
  });
});
