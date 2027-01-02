import { STATUS_CODES } from 'http';

import { ErrorRequestHandler, RequestHandler } from 'express';

import { ValidationError } from '../utils/formatters';
import { LimitError, bodyTooLarge, dataField } from '../utils/limits';

/** The body of every error response. `field` is the path of the value, when one is known. */
export type ErrorBody = { error: string; field?: string };

export type ErrorResponse = { status: number; body: ErrorBody };

const bodyOf = (error: string, field?: string): ErrorBody => (field ? { error, field } : { error });

/**
 * The 4xx status an error carries, as the errors of the body parser and of the router do.
 * @param error The error.
 * @returns The status, or undefined when the error carries none from 400 to 499.
 */
const clientStatusOf = (error: unknown) => {
  const { status, statusCode } = (error ?? {}) as { status?: unknown; statusCode?: unknown };
  const value = typeof status === 'number' ? status : statusCode;
  return typeof value === 'number' && Number.isInteger(value) && value >= 400 && value <= 499
    ? value
    : undefined;
};

/**
 * Decide the response for an error. The text is fixed wording, field paths, limit names and
 * numbers: it never holds a value from the request, the message of an unexpected error or a stack.
 * @param error The error a request ended with.
 * @returns The status and the JSON body.
 */
export const toErrorResponse = (error: unknown): ErrorResponse => {
  if (error instanceof ValidationError || error instanceof LimitError) {
    return { status: 400, body: bodyOf(error.message, error.field) };
  }

  // The body parser names what went wrong in `type`.
  const type = (error as { type?: unknown } | null)?.type;
  if (type === 'entity.too.large') return toErrorResponse(bodyTooLarge());
  if (type === 'entity.parse.failed') {
    return { status: 400, body: bodyOf(`${dataField}: must be valid JSON`, dataField) };
  }

  const status = clientStatusOf(error);
  if (status !== undefined) {
    return { status, body: bodyOf((STATUS_CODES[status] ?? 'Bad Request').toLowerCase()) };
  }

  return { status: 500, body: bodyOf('internal error') };
};

/** Answer a request for a path or method this service does not serve. */
export const notFound: RequestHandler = (req, res) => {
  res.status(404).json(bodyOf('not found'));
};

/**
 * The error handler of the service: every error is answered with a JSON body of `error` and, when
 * known, `field`. An unexpected error is logged here and answered with a fixed message.
 */
export const errorHandler: ErrorRequestHandler = (error, req, res, next) => {
  if (res.headersSent) {
    next(error);
    return;
  }

  const { status, body } = toErrorResponse(error);
  if (status >= 500) console.error('[server]: the request failed.', error);
  res.status(status).json(body);
};
