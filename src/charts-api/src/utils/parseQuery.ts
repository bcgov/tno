import { Request } from 'express';

import { ValidationError } from './formatters';

/**
 * Read a query parameter that is given at most once.
 * @param req HTTP request object.
 * @param name The query parameter name.
 * @returns The text of the parameter, or undefined when it is not given.
 * @throws ValidationError when the parameter is given more than once or as a nested value.
 */
export function getString(req: Request, name: string) {
  const value = req.query[name];
  if (value === undefined) return undefined;
  if (typeof value !== 'string') throw new ValidationError(name, 'must be given once');
  return value;
}

/**
 * Read a query parameter that is a whole number written in digits only.
 * @param req HTTP request object.
 * @param name The query parameter name.
 * @returns The number, or undefined when the parameter is not given.
 * @throws ValidationError when the parameter is not a whole number.
 */
export function getInt(req: Request, name: string) {
  const value = getString(req, name);
  if (value === undefined) return undefined;
  if (!/^[0-9]+$/.test(value)) throw new ValidationError(name, 'must be a whole number');
  return Number(value);
}
