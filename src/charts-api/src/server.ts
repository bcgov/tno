import dotenv from 'dotenv';
import { createApp } from './app';
import { callerKeyVariable, checkCallerKey } from './middleware/callerKey';

dotenv.config();

let callerKey: string;
try {
  callerKey = checkCallerKey(process.env[callerKeyVariable]);
} catch (error) {
  // The message names the variable and the rule; it does not hold the value.
  console.error(`[server]: ${(error as Error).message} The server did not start.`);
  process.exit(1);
}

const port = process.env.PORT;

createApp({ callerKey }).listen(port, () => {
  console.log(`⚡️[server]: Server is running at http://localhost:${port}`);
});
