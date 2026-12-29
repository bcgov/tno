import { createHash, timingSafeEqual } from 'crypto';

import { RequestHandler } from 'express';

/** The request header that carries the caller key. */
export const callerKeyHeader = 'X-Charts-Key';

/** The environment variable that holds the caller key of this service. */
export const callerKeyVariable = 'CHARTS_API_KEY';

/** The shortest caller key this service starts with, in characters. */
export const minCallerKeyLength = 32;

const digest = (value: string) => createHash('sha256').update(value, 'utf8').digest();

/**
 * Check the caller key this service is configured with. Whitespace around the value is not part of
 * the key: a value read from a file usually ends in a line break.
 * @param value The configured value.
 * @returns The caller key, without the whitespace around it.
 * @throws Error when the value is not set or is too short. The message does not hold the value.
 */
export const checkCallerKey = (value: string | undefined): string => {
  const key = value?.trim() ?? '';
  if (key === '') {
    throw new Error(`${callerKeyVariable} is not set.`);
  }
  if (key.length < minCallerKeyLength) {
    throw new Error(`${callerKeyVariable} must be at least ${minCallerKeyLength} characters.`);
  }
  return key;
};

/**
 * Create the middleware that lets a request through only when its `X-Charts-Key` header equals the
 * caller key. Whitespace around either value is left out. The SHA-256 digests of the two values
 * are compared in constant time. Any other request is answered 401. The key and the supplied value
 * are never logged.
 * @param configured The caller key of this service.
 * @returns Express middleware.
 * @throws Error when the caller key is not set or is too short.
 */
export const requireCallerKey = (configured: string | undefined): RequestHandler => {
  const expected = digest(checkCallerKey(configured));

  return (req, res, next) => {
    const supplied = req.get(callerKeyHeader);
    if (supplied === undefined || !timingSafeEqual(digest(supplied.trim()), expected)) {
      res.status(401).json({ error: 'unauthorized' });
      return;
    }
    next();
  };
};
