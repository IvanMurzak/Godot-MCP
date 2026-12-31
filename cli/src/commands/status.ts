import { Command } from 'commander';
import * as ui from '../utils/ui.js';
import { verbose } from '../utils/ui.js';
import { resolveAndValidateProjectPath } from '../utils/connection.js';
import { SIGN_IN_READ_LIMIT_MS } from '../utils/sign-in-store.js';
import { connectionForCommand, sendAndRenew } from '../utils/editor-connection.js';
import { StoreWait } from '../utils/cloud-sign-in.js';
import { findGodotProcess } from '../utils/godot-process.js';
import { describeProbeFailure, probe, probeHeaders, probeServerData, withoutToken } from '../utils/probe.js';
import { ExitCode } from '../utils/exit-codes.js';
import { CommandOutput, addFormatOption, parseFormat, parseIntFlag } from '../utils/output.js';

interface StatusOptions {
  path?: string;
  url?: string;
  token?: string;
  timeout?: string;
  format?: string;
}

export const statusCommand = addFormatOption(
  new Command('status')
    .description('Check Godot editor and MCP server connection status')
    .argument('[path]', 'Godot project path (used to detect a running editor and validate project.godot)')
    .option('--path <path>', 'Godot project path')
    .option('--url <url>', 'MCP server base URL (defaults to GODOT_MCP_HOST/cloud)')
    .option('--token <token>', 'Bearer token override (defaults to GODOT_MCP_TOKEN)')
    .option('--timeout <ms>', 'Probe timeout in milliseconds (default: 5000)', '5000'),
).action(async (positionalPath: string | undefined, options: StatusOptions, command: Command) => {
  // Explicitly typed: `finish` returns `never`, which narrows only through a declared type.
  const output: CommandOutput = new CommandOutput('status', parseFormat(options.format));
  const timeoutMs = parseIntFlag(options.timeout, '--timeout');
  // The default is for the server's answer: too short for a PowerShell that starts slowly.
  const signInMs = command.getOptionValueSource('timeout') === 'default' ? SIGN_IN_READ_LIMIT_MS : timeoutMs;
  const projectPath = resolveAndValidateProjectPath(positionalPath, options);
  // The server the project's editor serves: its mode decides (Cloud with the sign-in; never signed in: the local one).
  const conn = await connectionForCommand(output, projectPath, { ...options, storeWait: new StoreWait(() => signInMs, timeoutMs) });
  const { url: serverUrl } = conn;

  probeHeaders(conn.token); // An unsendable token fails before anything is printed.

  ui.heading('Godot-MCP Status');
  ui.label('Project', projectPath);
  ui.divider();

  // 1. Godot process detection
  ui.heading('Godot Editor Process');
  const proc = findGodotProcess(projectPath);
  if (proc) {
    ui.success(`Godot is running (PID: ${proc.pid})`);
  } else {
    ui.warn('Godot is not running with this project');
  }

  // 2. MCP server check
  ui.heading('MCP Server');
  ui.label('URL', serverUrl);

  const spinner = ui.startSpinner(`Probing ${serverUrl}...`);
  const result = await sendAndRenew(conn, (token) => probe(serverUrl, probeHeaders(token), timeoutMs));
  if (result.ok) {
    spinner.success('Connected');
    verbose(`Server response: ${withoutToken(JSON.stringify(result.data), conn.token)}`);
  } else if (result.state === 'no-editor') {
    spinner.warning('Running, no Godot editor connected');
  } else {
    const what = { 'unreachable': 'Not available', 'sign-in-refused': 'Sign-in refused', 'legal-acceptance-required': 'New Terms to accept', 'server-error': 'Answered with an error' };
    spinner.error(`${what[result.state]} (${result.reason})`);
  }

  ui.divider();

  const data = {
    projectPath,
    editor: { running: proc !== null, pid: proc?.pid ?? null },
    server: probeServerData(serverUrl, result),
  };
  if (result.ok) {
    ui.success('MCP server is reachable — ready for tool calls');
    output.finish(ExitCode.Success, data);
  }
  const { exitCode, error } = describeProbeFailure(result, conn, projectPath);
  ui.error(error.message);
  output.finish(exitCode, data, [error]);
});
