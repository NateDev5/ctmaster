import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

function fromDotEnv(key: string): string | undefined {
  const file = join(__dirname, '..', '..', '..', '.env');
  if (!existsSync(file)) return undefined;
  const line = readFileSync(file, 'utf8').split('\n').find(l => l.startsWith(`${key}=`));
  return line?.slice(key.length + 1).trim();
}

export const MVC_URL = process.env.MVC_URL ?? 'http://localhost:5160';
export const API_URL = process.env.API_URL ?? 'http://localhost:5156';

export const PASSWORD = process.env.SEED_DEFAULT_PASSWORD ?? fromDotEnv('SEED_DEFAULT_PASSWORD') ?? '';
if (!PASSWORD) throw new Error('Set SEED_DEFAULT_PASSWORD (or keep it in the repo .env) so the tests can log in.');

export const ADMIN = 'admin@ctmaster.local';
export const MAYA = 'maya.chen@ctmaster.local';
export const LIAM = 'liam.tremblay@ctmaster.local';
