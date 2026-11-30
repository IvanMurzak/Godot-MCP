import { describe, expect, it } from 'vitest';
import * as fs from 'fs'; import * as os from 'os'; import * as path from 'path';
import { runCliAsync } from './helpers/cli.js';
const pkg = JSON.parse(fs.readFileSync(path.resolve(__dirname, '..', 'package.json'), 'utf-8')) as { version: string };
describe('a subcommand\'s own --version', () => {
  it('install-extension --version <x> reaches the command', async () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'gmcp-ver-'));
    fs.writeFileSync(path.join(dir, 'project.godot'), 'config_version=5\n');
    fs.writeFileSync(path.join(dir, 'G.csproj'), '<Project Sdk="Godot.NET.Sdk/4.5.1">\n</Project>\n');
    const r = await runCliAsync(['install-extension', 'com.IvanMurzak.Godot.MCP.CSG', '--version', '1.1.2', '--path', dir]);
    expect(r.stdout.trim()).not.toBe(pkg.version);
    expect(fs.readFileSync(path.join(dir, 'G.csproj'), 'utf-8')).toContain('Include="com.IvanMurzak.Godot.MCP.CSG" Version="1.1.2"');
    fs.rmSync(dir, { recursive: true, force: true });
  });
  it.each([['--version', '9.9.9'], ['--version=9.9.9']])('install-plugin %s is not the CLI version', async (...args) => {
    // --source wins over --version, so nothing is downloaded: a missing source must be what fails.
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'gmcp-ver-'));
    fs.writeFileSync(path.join(dir, 'project.godot'), 'config_version=5\n');
    const r = await runCliAsync(['install-plugin', ...args, '--source', path.join(dir, 'none'), dir]);
    expect(r.exitCode).toBe(1);
    expect(r.stdout).toContain('does not contain a godot_mcp addon');
    fs.rmSync(dir, { recursive: true, force: true });
  });
  it('godot-cli --version still prints the CLI version', async () => {
    const r = await runCliAsync(['--version']);
    expect([r.exitCode, r.stdout.trim()]).toEqual([0, pkg.version]);
  });
});
