// The commands that use the stored ai-game.dev sign-in, for the tests of its renewal.
import type { World } from './token-servers.js';

export function signInCommands(world: () => World): [name: string, args: () => string[]][] {
  const dir = () => world().dir;
  return [
    ['status', () => ['status', dir(), '--format', 'json']],
    ['wait-for-ready', () => ['wait-for-ready', dir(), '--interval', '300', '--format', 'json', '--timeout', '8000']],
    ['run-tool', () => ['run-tool', 'ping', dir()]],
    ['run-system-tool', () => ['run-system-tool', 'ping', dir()]],
    ['rql', () => ['rql', 'scenes', '--path', dir()]],
    ['exec', () => ['exec', '1 + 1', '--path', dir()]],
    ['tools', () => ['tools', '--path', dir()]],
  ];
}

export async function until(condition: () => boolean): Promise<void> {
  for (const end = Date.now() + 5000; !condition(); await new Promise((resolve) => setTimeout(resolve, 10))) {
    if (Date.now() > end) throw new Error('it did not happen within 5 s');
  }
}
