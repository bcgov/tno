import express from 'express';
import favicon from 'serve-favicon';
import path from 'path';
import { requireCallerKey } from './middleware/callerKey';
import { errorHandler, notFound } from './middleware/errors';
import { chartRoutes, publicRoutes } from './routes';

export type AppOptions = {
  /** The key a caller sends in the `X-Charts-Key` header. */
  callerKey: string | undefined;
};

/**
 * Create the Express application. `GET /health` is served to anyone. Everything after it needs the
 * caller key: `POST /base64/:type` draws a chart, and any other path or method is answered 404.
 * Every error is answered by one handler with a JSON body.
 * @param options The application options.
 * @returns The Express application.
 * @throws Error when the caller key is not set or is too short.
 */
export const createApp = ({ callerKey }: AppOptions) => {
  const server = express();

  server.use(publicRoutes);
  server.use(requireCallerKey(callerKey));
  server.use(favicon(path.join(__dirname, '../public/images', 'favicon.ico')));
  server.use(chartRoutes);
  server.use(notFound);
  server.use(errorHandler);

  return server;
};
