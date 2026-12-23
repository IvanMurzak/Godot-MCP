# Releasing Godot-MCP

How a new version of **Godot-MCP** is built, published, and distributed.

There are two distribution artifacts, both cut from the **same release version**:

1. the **addon source folder** (`addons/godot_mcp/`), shipped as
   - a **GitHub Release** with a versioned `godot-mcp-addon-<version>.zip` attached, and
   - a **Godot Asset Library** entry that points at that repository/version; and
2. the **`godot-cli`** npm package (`cli/`), published to the public npm registry.

The core addon does **not** publish a NuGet package of its own — see [NuGet](#nuget-decision) below. The optional
extensions under `extensions/` are separate NuGet packages with their own versions, released by
`release_extensions.yml` ([EXTENSION-MONOREPO.md](EXTENSION-MONOREPO.md)).

The **MCP server is NOT released from this repo.** The addon consumes the shared
[GameDev-MCP-Server](https://github.com/IvanMurzak/GameDev-MCP-Server) (binary `gamedev-mcp-server`),
released from its own repo on its own version line. See
[Server version pin](#server-version-pin-shared-gamedev-mcp-server) below.

## Server version pin (shared GameDev-MCP-Server)

The addon downloads and runs the shared server release pinned by the **`ServerVersion` constant** in
[`addons/godot_mcp/Runtime/Connection/GodotMcpServerView.cs`](../addons/godot_mcp/Runtime/Connection/GodotMcpServerView.cs).
The addon version (`plugin.cfg`, 0.x) and the server version (the `ServerVersion` constant above) are **decoupled** — never derive one
from the other. Bumping the consumed server = changing the `ServerVersion` constant. **Ordering rule:** the
pinned `v<ServerVersion>` release (with all 7 `gamedev-mcp-server-<rid>.zip` assets) must already exist on
GameDev-MCP-Server **before** cutting an addon release that pins it — otherwise every consumer's local
server download 404s.

## Version source of truth (addon ⇄ cli reconciliation)

The release version has a **single source of truth: the `version` field in
[`addons/godot_mcp/plugin.cfg`](../addons/godot_mcp/plugin.cfg)**. That value:

- names the GitHub Release tag (`v<version>`) and the addon zip (`godot-mcp-addon-<version>.zip`);
- is written into `cli/package.json` **at publish time** by the deploy workflow via
  `npm version <version> --no-git-tag-version --allow-same-version`, so the published npm package
  always matches the addon release. The `cli/package.json` `version` committed in the repo is
  therefore advisory — the release pipeline overwrites it to match `plugin.cfg` before `npm publish`.

To bump the release version, run `scripts/bump-version.mjs` (below), never edit `plugin.cfg` alone: the script
also moves `cli/package.json`, the fallback version constants and the `cli/CHANGELOG.md` entries.

---

## How to cut a release

The release is performed by [`.github/workflows/release.yml`](../.github/workflows/release.yml),
which also contains the npm publish directly (npm Trusted Publishing is bound to `release.yml`; it is
deliberately not a reusable workflow). It runs **only on a manual `workflow_dispatch`** — merging a
version bump to `main` publishes **nothing**. Every `test_*.yml` is a `workflow_call` child with no
trigger of its own, so the only path to a publish is a dispatch of `release.yml`.

1. **Bump the version.** Run the release helper from the repository root:

   ```bash
   node scripts/bump-version.mjs 0.2.0 --dry-run
   node scripts/bump-version.mjs 0.2.0
   ```

   The helper updates the canonical `addons/godot_mcp/plugin.cfg` version plus the release-adjacent
   files that must stay in sync (`cli/package*.json`, the fallback plugin version, and the Asset
   Library submission notes). It also turns the entries under `## Unreleased` in `cli/CHANGELOG.md`
   into the dated section of the new version (not for a pre-release version); add an entry merged between
   the bump and the release to that section by hand. Land the resulting changes on `main` through the
   normal PR flow. No manual tag push is required — the pipeline derives the tag from `plugin.cfg`.

2. **(Optional) dry run.** `gh workflow run release.yml -R IvanMurzak/Godot-MCP --ref main -f dry_run=true`
   runs every test and build job and publishes nothing (no npm, no tag, no Release, no AssetLib, no
   Discord — those jobs show as `skipped`). A dry run on an already-tagged version warns and continues.

3. **Dispatch the release** on `main`:
   `gh workflow run release.yml -R IvanMurzak/Godot-MCP --ref main -f dry_run=false`. `release.yml`:
   - `check-version-tag` fails a non-dry run on any ref other than `refs/heads/main`, reads `version`
     from `plugin.cfg`, and **fails** if `v<version>` already exists (a dispatch never "succeeds"
     having done nothing). It also warns if the pinned GameDev-MCP-Server release is missing, and
     `scripts/release_dependency_guard.py` **fails** every run (dry runs too) while a shipped NuGet pin
     (`Godot-MCP.csproj`, the extension csprojs, `cli/src/utils/addon-deps.ts`) is a pre-release or not
     on nuget.org, or a local feed such as `prerelease-packages/` is a restore source. `release_extensions.yml`
     runs the same guard first;
   - the test gate runs — the .NET build+test, the `godot-cli` node tests (`test_cli.yml`), and the
     Godot 4.3 → 4.7 matrix (addon-load smoke, dock-reload guard, from-scratch e2e install) plus
     Godot 4.8 on a net10.0 testbed (addon-load smoke, dock-reload guard). The
     runtime-harness legs run too but are advisory (not in the publish `needs:`);
   - `build-addon` generates `addons/godot_mcp/nuget-deps.json` from `Godot-MCP.csproj`
     (`scripts/write-nuget-deps.mjs`; gitignored, never committed) and zips `addons/godot_mcp/` into
     `godot-mcp-addon-<version>.zip` (excluding `*.uid`, `*.import`, `bin/`, `obj/`, `.godot/`).
     `godot-cli install-plugin` reads that manifest to pin the consumer csproj to the NuGet versions
     of the addon it installs, not to its own build's constants;
   - `publish-npm` sets `cli/package.json` to the release version, runs `npm ci && npm run
     build && npm test`, then **publishes `godot-cli` to npm** with `npm publish --access public
     --provenance` via **OIDC Trusted Publishing** (no `NPM_TOKEN` — see
     [npm Trusted Publisher prerequisite](#npm-trusted-publisher-prerequisite-first-publish-only)).
     It skips the publish when that exact version is already on npm;
   - `release-addon` then creates the **GitHub Release** + `v<version>` tag (on the dispatched commit)
     with the zip attached and auto-generated notes. The tag comes **after** the npm publish so a
     failed publish can simply be re-dispatched;
   - `verify-published` polls npm for `godot-cli@<version>` and checks the Release carries the zip,
     then `e2e-published-4-{3..7}` install the **just-published** `godot-cli` from the registry and let
     it download the addon from the Release, across the Godot matrix. The run is green only if they pass;
   - `assetlib-edit` (advisory) and `publish_discord` run last.

4. **Verify.** Check the new Release at
   `https://github.com/IvanMurzak/Godot-MCP/releases/tag/v0.2.0` (zip attached, notes right) and the
   npm package at `https://www.npmjs.com/package/godot-cli`.

5. **Check the website's install guide.** See
   [After the release](#after-the-release-the-websites-install-guide). Do this for train releases too.

### After the release: the website's install guide

<https://ai-game.dev/docs/wiki/godot/installation> shows a `.csproj` block with the exact package versions of
the newest addon, for people who install by hand, and <https://ai-game.dev/docs/wiki/godot/cli> lists every
`godot-cli` command and flag. Nothing updates them automatically and no check notices when they are old. Their
source is in the separate **AI-Game-Dev-Server** repo, under `frontend/wiki/godot/`.

1. **Did the packages change?** Compare with the version the page names now (above the XML block of
   `installation.md`), not with the previous release: an earlier update may have been missed.

   ```bash
   git fetch --tags
   git diff v<version on the page> v<new> -- Godot-MCP.csproj
   ```

   They changed if a `PackageReference` was added, removed or has another version or `Condition`, or if the
   `EmbeddedResource` line changed. (`nuget-deps.json` in the release zip is the same package list.) Then edit
   `installation.md`: the XML block, the addon version above it and in the warning below it, the `--version`
   example (also in `cli.md`), the package table when a package was added or removed, and `updated:` in the header.
2. **Did `godot-cli` change?** Compare `npx godot-cli@<new> commands` with the same output of the version that
   the first paragraph of `cli.md` names. Bring new or changed commands, flags and exit codes into `cli.md`, and
   update that version and `updated:` in the header.
3. **Nothing changed in 1 and 2?** Then stop here. The page's warning tells readers of another addon version where to look.
4. **Translate.** Never edit the 7 translations (`<page>.<lang>.md`: de, es, ja, ko, pt-BR, zh-Hans, zh-Hant) by
   hand. In `frontend/`, after `npm ci`, run `npm run wiki:translate -- godot/installation godot/cli`. It needs the
   DeepSeek key (`DEEPSEEK_API_KEY`, or `--key-file <path>`) and skips pages that did not change. It must end with
   `0 failed`; run it again for a failed language. An English page with an old translation loses that localized
   page on the site. Then run `npx vitest run tests/lib/wiki`.
5. **Ship.** Open a pull request into `main` of AI-Game-Dev-Server and merge it on green CI. Merging publishes
   nothing: wiki pages go live with the next server deploy (only blog posts are published on merge). Check the live
   page after that deploy.

### npm Trusted Publisher prerequisite (first publish only)

The npm publish uses **OIDC Trusted Publishing** — there is intentionally **no `NPM_TOKEN` secret**.
Before the **first** real publish can succeed, the maintainer must configure a **Trusted Publisher**
for the `godot-cli` package on npmjs.com, authorizing this repository and the `release.yml`
workflow. See <https://docs.npmjs.com/trusted-publishers>. Until that is configured, the `npm
publish` step fails authentication, and because the Release is cut only after the publish, no
Release or tag is created. This is a deliberate maintainer gate (see [GATES](#gates--what-requires-the-maintainer-ivan)).

### Re-dispatching after a failure

A failure **before** `release-addon` (tests, build, npm publish) leaves no tag, so fix the cause and
dispatch again — an npm version that did get published is skipped. Once the `v<version>` tag exists
the version guard fails every further real dispatch of that version: bump to a new version instead.

---

## Godot Asset Library submission

Only the core addon has an Asset Library entry. Extensions are not submitted there
([`EXTENSION-MONOREPO.md`](EXTENSION-MONOREPO.md#godot-asset-library)).

The Godot Asset Library is the discoverable in-editor channel (*AssetLib* tab). It has two distinct
operations:

- The **one-time INITIAL submission** of a brand-new asset entry, and the **moderator approval** that
  follows it — these remain **manual web-form steps** performed by the maintainer at
  <https://godotengine.org/asset-library/>. They are NOT automated (see
  [First submission](#first-submission-one-time) and [GATES](#gates--what-requires-the-maintainer-ivan)).
- The **per-release VERSION EDIT** (bumping **Version** + **Download Commit** on the *existing* entry on
  every later release) is now **automated** by the `assetlib-edit` job in
  [`release.yml`](../.github/workflows/release.yml). On each real version bump that cuts a release, after
  the GitHub Release is created, the job submits the edit via the pinned
  [`deep-entertainment/godot-asset-lib-action`](https://github.com/deep-entertainment/godot-asset-lib-action)
  (`addEdit` mode). The Godot moderator still reviews each submitted edit before it goes live.

The version edit no longer requires opening the web form by hand for routine releases — but the
**INITIAL** submission (which creates the asset id the automation targets) is still a manual first step.
The core addon's entry exists: [asset 5245](https://godotengine.org/asset-library/asset/5245).

A **ready-to-paste submission package** — every form field's exact value, plus the icon and preview
URLs — is maintained at [`docs/assetlib/SUBMISSION.md`](assetlib/SUBMISSION.md). Use it for the manual
INITIAL submission; the automated per-release edit renders the same field values from
[`.github/assetlib/edit.hbs`](../.github/assetlib/edit.hbs) (keep the two in sync).

### Automated version edit — required GitHub config

The `assetlib-edit` job reads its credentials and the asset id ONLY from GitHub-managed config (nothing
is hardcoded). Set these in the repository **Settings → Secrets and variables → Actions**:

| Name | Kind | Purpose |
| --- | --- | --- |
| `GODOT_ASSETLIB_USERNAME` | **Secret** | The maintainer's godotengine.org Asset Library username. |
| `GODOT_ASSETLIB_PASSWORD` | **Secret** | That account's Asset Library password (the action logs in and obtains a session token). |
| `GODOT_ASSETLIB_ASSET_ID` | **Variable** | The numeric asset id of the existing Godot-MCP entry (assigned by the Asset Library after the INITIAL submission is approved). |

Until all three are configured, the `assetlib-edit` workflow run fails authentication and shows up
**red** — but it is isolated: the GitHub Release and the npm `deploy` publish are unaffected (they do not
depend on it). The asset id only exists after the INITIAL submission, so this automation becomes
effective from the **second** release onward.

The `assetlib-edit` job only dispatches [`assetlib_edit.yml`](../.github/workflows/assetlib_edit.yml),
which does the submission on the owner's self-hosted Linux host (`runs-on: [self-hosted, linux, x64,
rm-ivan-ms-a2-linux-x64]`, a runner-manager policy on `ivan-ms-a2`, one slot, 10-minute timeout). Since
2026-11-24 Cloudflare in front of godotengine.org answers the action's login from GitHub-hosted runners
with a bare 403 (no API `error` field), while the same request from the owner's network reaches the API.
Being a separate run, it never keeps the release run open: if that host is offline the edit waits in its
own queue (GitHub drops it after 24 h) and the release, the train and the next release are unaffected.
So a green release does NOT mean the edit was submitted: check the latest `assetlib-edit` workflow run.
To re-submit by hand: `gh workflow run assetlib_edit.yml --ref main -f version=X.Y.Z -f commit=<sha of
tag vX.Y.Z>` (it refuses a commit the tag does not point at).

Trust boundary: runner-manager routes by labels, not by event, so a `pull_request` workflow edited in a
fork PR could request this host's labels. Fork code is kept off it only by the repository's fork-PR
approval (required for all external contributors): never approve a fork run that changes
`.github/workflows/**`.

The rendered field values (title, description, category, godot_version, license, repo/issues URLs, icon
URL) live in [`.github/assetlib/edit.hbs`](../.github/assetlib/edit.hbs); `version_string` and
`download_commit` are injected at run time from the canonical version (`plugin.cfg` via
`check-version-tag`) and the released commit (`github.sha`).

The notes below are the manual-procedure reference; the field values live in `SUBMISSION.md` /
`edit.hbs` so they are versioned and easy to update.

### Form-field requirements (verified against the Asset Library docs)

The submission form (per the
[official docs](https://docs.godotengine.org/en/stable/community/asset_library/submitting_to_assetlib.html))
has these field constraints worth knowing before you start:

- **Category** decides whether the entry is an **Addon** or a **Project** — there is no separate "Type"
  field. The category list is split into Addon-side and Project-side groups; pick an Addon-side category
  so the entry shows in the in-editor *AssetLib* tab (a Project entry is visible only in the Project
  Manager). Use **Tools** — the Addon-side categories are: 2D Tools, 3D Tools, Shaders, Materials,
  **Tools**, Scripts, Misc.
- **Icon URL** must be a **square (1:1) PNG or JPG, minimum 128×128** — **SVG is NOT accepted**. A raw
  GitHub URL is required, e.g.
  `https://raw.githubusercontent.com/IvanMurzak/Godot-MCP/main/addons/godot_mcp/icon.png`. A
  512×512 PNG ships at [`addons/godot_mcp/icon.png`](../addons/godot_mcp/icon.png) for exactly this.
- **Godot version** is a **single version per submission** — submit against the lowest supported
  (`4.3`); the addon also runs on 4.4 / 4.5 but each extra version would need its own entry.
- **Download Commit** is a specific commit **hash** (not a tag): use the commit that the `v<version>`
  release tag points at. The Asset Library downloads a GitHub *source archive* of the repo at that
  commit. The root [`.gitattributes`](../.gitattributes) `export-ignore` entries (see
  [Why a `.gitattributes` export-ignore](#why-a-gitattributes-export-ignore) below) trim that archive
  down to just `addons/godot_mcp/` (plus `LICENSE` / `README.md`), so the consumer receives the addon
  source under `addons/godot_mcp/` exactly as it sits on `main` at that tag — and nothing else.
- **License** = **Apache-2.0**.
- **Description** is **plain text** today (Markdown is planned but not live) — keep it prose, no
  Markdown syntax.
- **Preview** (optional) accepts up to three images / YouTube videos with thumbnail URLs; use the
  promo images under `docs/img/promo/` via their raw URLs.

### Why a `.gitattributes` export-ignore

The Asset Library does **not** download the curated `godot-mcp-addon-<version>.zip` from the GitHub
Release — it downloads a **GitHub source archive of the whole repo** at the Download Commit. Without
intervention that archive would carry `cli/`, `Godot-MCP.Tests/`, `Godot-Tests/`,
`Godot-MCP.csproj`, `Godot-MCP.sln`, `docs/`, `.github/`, and `AGENTS.md` straight into the consumer's
project. Because Godot's mono build compiles **every** `.cs` under a project into one assembly, that
stray test C# would land in the consumer's project and **break their build** — the opposite of
the install story this release promises.

The root [`.gitattributes`](../.gitattributes) prevents this. Its
[`export-ignore`](https://git-scm.com/docs/gitattributes#_creating_an_archive) entries mark every
top-level path **except** `addons/` (and `LICENSE` / `README.md`) so `git archive` — and therefore the
GitHub source archives the Asset Library serves — omit them. The result is an addon-only snapshot.

This is **archive-only**: `export-ignore` changes nothing in the working tree, in CI, or in the
`release.yml` `build-addon` job (which zips `addons/godot_mcp/` directly and never calls
`git archive`). After editing the ignore list, verify the snapshot contains only the intended paths:

```bash
git archive HEAD | tar -t          # should list only addons/, LICENSE, README.md
```

The `.gitattributes` lives at the tagged commit, and that tagged snapshot is immutable once the Asset
Library references it — so the export-ignore set must be correct **in the release PR**, not patched
afterwards.

### First submission (one-time)

1. Cut the GitHub Release first (the version bump, then a dispatch of `release.yml` → `v<version>` tag + addon zip). The
   Asset Library entry references the released commit, so the release must exist.
2. Sign in at <https://godotengine.org/asset-library/> with the maintainer's godotengine.org account.
3. Click **Submit Asset** and fill every field from
   [`docs/assetlib/SUBMISSION.md`](assetlib/SUBMISSION.md). Set **Download Commit** to the commit hash
   the `v<version>` tag points at (`git rev-list -n1 v<version>`).
4. Submit. A Godot Asset Library moderator reviews and approves the entry (this can take days).

### Subsequent-version updates (every later release — AUTOMATED)

The Asset Library entry is **edited in place** — you do NOT create a new entry per version. Once the
INITIAL submission exists and the three GitHub config entries above are set, this is **automated**:

1. Cut the new GitHub Release (`scripts/bump-version.mjs`, merge, dispatch `release.yml` → tags `v<newversion>`).
2. The `assetlib-edit` job runs after the Release (and its post-publish verification) and dispatches `assetlib_edit.yml`, which submits the edit — it bumps the
   **Version** to the new `plugin.cfg` semver (`version_string`) and sets **Download Commit** to the
   released commit (`github.sha`). The other field values come from `.github/assetlib/edit.hbs`.
3. The Godot Asset Library moderator reviews the submitted edit before it goes live (same as a manual
   edit — automation only fills + submits the form, it does not bypass moderation).

If the automated edit fails (a red `assetlib-edit` workflow run — e.g. credentials not yet configured, or the
asset id is wrong), re-dispatch it (above) or fall back to the manual edit: sign in, open the existing **Godot-MCP** asset, click
**Edit**, bump **Version** + **Download Commit** (`git rev-list -n1 v<newversion>`), and submit.

> Keep [`.github/assetlib/edit.hbs`](../.github/assetlib/edit.hbs) and
> [`docs/assetlib/SUBMISSION.md`](assetlib/SUBMISSION.md) in sync, and update both (plus the long
> description / previews) only when a field actually changes — so the automated edit and the manual
> reference always reflect what is live.

---

## NuGet decision

**Godot-MCP does NOT publish its own NuGet package.** It *consumes* six upstream packages from
nuget.org as `PackageReference`s, pinned and owned by the upstream release pipelines (never bumped
in this repo):

| Package | Version | Role |
| --- | --- | --- |
| `com.IvanMurzak.McpPlugin` | `9.1.1` | MCP plugin client (transitively pulls `McpPlugin.Common`) |
| `com.IvanMurzak.McpPlugin.Rql` | `9.1.1` | RQL layer of McpPlugin: tool schemas, arguments and results |
| `com.IvanMurzak.Rql` | `0.6.1` | RQL, the value layer of every tool, editor and game (licensed separately under PolyForm Shield) |
| `com.IvanMurzak.CodeExec` + `com.IvanMurzak.CodeExec.Roslyn` | `0.5.1` | Code-Exec runtime + source-only Roslyn adapter behind `csharp-exec` (PolyForm Shield) |
| `Microsoft.CodeAnalysis.CSharp` | `4.12.0` | Roslyn for `csharp-exec`; 4.12 keeps its dependencies at the .NET 8 framework versions |

Code-Exec and Roslyn are editor-only (RQL ships in games: in-game tools use it): their `PackageReference`s carry a `Condition` that leaves them out of
`ExportDebug` / `ExportRelease`, and `scripts/write-nuget-deps.mjs` marks them `editorOnly` in the zip's
`nuget-deps.json` so `godot-cli install-plugin` conditions them the same way ([ARCHITECTURE.md](ARCHITECTURE.md#editor-only-nuget-packages-no-roslyn-in-an-exported-game)).

The addon **source folder** — distributed via the GitHub Release zip and the Godot Asset Library
entry — plus the **`godot-cli` npm package** are the distribution channels for Godot-MCP. There
is no new NuGet package ID to claim and no NuGet publish secret to configure; `release.yml`
contains **no** `dotnet pack` / `dotnet nuget push` step, by design. (This is the
deliberate difference from the sibling `MCP-Plugin-dotnet` repo, whose `deploy.yml`
workflow DOES push NuGet packages — that repo IS the upstream publisher; Godot-MCP only *consumes*
NuGet packages, and publishes its **cli to npm** rather than to NuGet.)

---

## GATES — what requires the maintainer (Ivan)

Every action below is intentionally **out of scope for automation / agents** and must be performed
by the maintainer:

- **The version bump that triggers a release.** Releasing is gated on `plugin.cfg`'s version: only a
  maintainer-approved version bump landing on `main` opens the release gate. A no-bump merge is a
  no-op. No agent bumps the version to force a release.
- **Configuring the npm Trusted Publisher** for `godot-cli` (one-time, before the first publish).
  A manual step on npmjs.com authorizing this repo + `release.yml` to publish via OIDC. Until it is
  done, the `npm publish` step fails auth (the GitHub Release still succeeds). See
  [npm Trusted Publisher prerequisite](#npm-trusted-publisher-prerequisite-first-publish-only).
- **Godot Asset Library INITIAL submission + moderator approval.** Creating the brand-new asset entry
  is a manual web-form step at <https://godotengine.org/asset-library/>, and every submission (initial
  or edit) is reviewed by a Godot moderator. These are NOT automated. (The per-release **version edit**
  on the existing entry IS automated — see
  [Automated version edit](#automated-version-edit--required-github-config) — but it still goes through
  moderator review, and it depends on the maintainer having configured the
  `GODOT_ASSETLIB_USERNAME` / `GODOT_ASSETLIB_PASSWORD` secrets and the `GODOT_ASSETLIB_ASSET_ID`
  variable.)
- **Any future NuGet publishing** — new package IDs, `dotnet nuget push` steps, or NuGet
  publish secrets / trusted-publishing config. None exist today and none should be added without an
  explicit maintainer decision (the NuGet model is consume-only; see
  [NuGet decision](#nuget-decision)).
