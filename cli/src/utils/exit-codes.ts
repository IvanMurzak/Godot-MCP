// Process exit codes shared by godot-cli, unity-mcp-cli and unreal-mcp-cli: the contract lives in
// @baizor/gamedev-cli-core.

import type { ExitCodeValue as SharedExitCodeValue } from '@baizor/gamedev-cli-core';

export { ExitCode, EXIT_CODES as EXIT_CODE_TABLE } from '@baizor/gamedev-cli-core';

/** 4: `LEGAL_REFUSAL` (legal-refusal.ts), which cli-core 0.14.0 does not have yet. */
export type ExitCodeValue = SharedExitCodeValue | 4;
