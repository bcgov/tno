import { NextFunction, Request, Response } from 'express';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { ValidationError } from '../utils/formatters';
import { LimitError } from '../utils/limits';
import { errorHandler, notFound, toErrorResponse } from './errors';

/** An error shaped like the ones the body parser raises. */
const parserError = (status: number, type: string, message: string) =>
  Object.assign(new Error(message), { status, statusCode: status, type, expose: true });

/** A response that records the status and the body it is given. */
const responseOf = (headersSent = false) => {
  const answer: { status?: number; body?: unknown } = {};
  const res = {
    headersSent,
    status(status: number) {
      answer.status = status;
      return this;
    },
    json(body: unknown) {
      answer.body = body;
      return this;
    },
  } as unknown as Response;
  return { answer, res };
};

afterEach(() => {
  vi.restoreAllMocks();
});

describe('toErrorResponse', () => {
  it('answers 400 with the field for a validation error', () => {
    const error = new ValidationError('options.plugins.datalabels.formatter', 'must be an object');

    expect(toErrorResponse(error)).toEqual({
      status: 400,
      body: {
        error: 'options.plugins.datalabels.formatter: must be an object',
        field: 'options.plugins.datalabels.formatter',
      },
    });
  });

  it('answers 400 with the limit name for a request over a limit', () => {
    expect(toErrorResponse(new LimitError('maxWidth', 'must be 4000 or less', 'width'))).toEqual({
      status: 400,
      body: { error: 'width: must be 4000 or less (limit maxWidth)', field: 'width' },
    });
  });

  it('leaves the field out when the limit is not on one value', () => {
    const response = toErrorResponse(new LimitError('maxArea', 'width times height must be less'));

    expect(response.status).toBe(400);
    expect(response.body).toEqual({ error: 'width times height must be less (limit maxArea)' });
    expect(response.body).not.toHaveProperty('field');
  });

  it('answers 400 naming the body limit when the body is too large', () => {
    const error = parserError(413, 'entity.too.large', 'request entity too large');

    expect(toErrorResponse(error)).toEqual({
      status: 400,
      body: { error: 'data: must be 1048576 bytes or less (limit maxBodyBytes)', field: 'data' },
    });
  });

  it('answers 400 with fixed text when the body is not JSON', () => {
    const error = parserError(400, 'entity.parse.failed', 'Unexpected token in JSON: sample text');

    expect(toErrorResponse(error)).toEqual({
      status: 400,
      body: { error: 'data: must be valid JSON', field: 'data' },
    });
  });

  it.each([
    [415, 'charset.unsupported', 'unsupported media type'],
    [415, 'encoding.unsupported', 'unsupported media type'],
    [400, 'request.aborted', 'bad request'],
    [400, 'request.size.invalid', 'bad request'],
  ])('keeps the %d status of the body parser (%s) with fixed text', (status, type, text) => {
    const response = toErrorResponse(parserError(status, type, 'sample text of the parser'));

    expect(response).toEqual({ status, body: { error: text } });
  });

  it('keeps a 4xx status given as statusCode', () => {
    const error = Object.assign(new Error('sample text'), { statusCode: 400 });

    expect(toErrorResponse(error)).toEqual({ status: 400, body: { error: 'bad request' } });
  });

  it.each([
    ['an error', new Error('sample text of an error')],
    ['a type error', new TypeError('sample text of a type error')],
    ['an error with a 5xx status', Object.assign(new Error('sample text'), { status: 503 })],
    [
      'an error with a status that is not a number',
      Object.assign(new Error('x'), { status: '400' }),
    ],
    ['an error with a status below 400', Object.assign(new Error('x'), { status: 200 })],
    ['a text', 'sample text'],
    ['nothing', undefined],
    ['null', null],
  ])('answers 500 with a fixed message for %s', (_, error) => {
    expect(toErrorResponse(error)).toEqual({ status: 500, body: { error: 'internal error' } });
  });
});

describe('errorHandler', () => {
  it('writes the status and a JSON body of error and field only', () => {
    const { answer, res } = responseOf();
    const next = vi.fn();

    errorHandler(new ValidationError('type', 'must be one of: bar'), {} as Request, res, next);

    expect(answer).toEqual({
      status: 400,
      body: { error: 'type: must be one of: bar', field: 'type' },
    });
    expect(next).not.toHaveBeenCalled();
  });

  it('answers an unexpected error without its message or its stack, and logs it', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {});
    const { answer, res } = responseOf();
    const error = new Error('sample text of an error');

    errorHandler(error, {} as Request, res, vi.fn());

    expect(answer).toEqual({ status: 500, body: { error: 'internal error' } });
    expect(JSON.stringify(answer.body)).not.toContain('sample text');
    expect(JSON.stringify(answer.body)).not.toContain('at ');
    expect(log).toHaveBeenCalledTimes(1);
    expect(log.mock.calls[0]).toContain(error);
  });

  it.each([['production'], ['development'], ['test']])(
    'answers the same body when NODE_ENV is %s',
    (environment) => {
      vi.stubEnv('NODE_ENV', environment);
      vi.spyOn(console, 'error').mockImplementation(() => {});
      const { answer, res } = responseOf();

      errorHandler(new Error('sample text'), {} as Request, res, vi.fn());

      expect(answer).toEqual({ status: 500, body: { error: 'internal error' } });
      vi.unstubAllEnvs();
    },
  );

  it('does not log a request it answers with a 4xx status', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {});
    const { res } = responseOf();

    errorHandler(
      new ValidationError('width', 'must be a whole number'),
      {} as Request,
      res,
      vi.fn(),
    );

    expect(log).not.toHaveBeenCalled();
  });

  it('passes the error on when the response has started', () => {
    const { answer, res } = responseOf(true);
    const next = vi.fn() as unknown as NextFunction;
    const error = new Error('sample text');

    errorHandler(error, {} as Request, res, next);

    expect(next).toHaveBeenCalledWith(error);
    expect(answer).toEqual({});
  });
});

describe('notFound', () => {
  it('answers 404 with a JSON body', () => {
    const { answer, res } = responseOf();

    notFound({} as Request, res, vi.fn());

    expect(answer).toEqual({ status: 404, body: { error: 'not found' } });
  });
});
