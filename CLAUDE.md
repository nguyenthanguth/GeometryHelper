# CLAUDE.md

Guidance for Claude Code, and any other coding agent, working in this repository. Part one is a set of working habits
adapted from [andrej-karpathy-skills](https://github.com/multica-ai/andrej-karpathy-skills); part two is what is
particular to GeometryHelper. Where the two differ, part two wins.

The habits lean towards care over speed. For a trivial change, use judgement.

## Part one: how to work

### 1. Think before coding

Don't assume, don't hide confusion, and say what the trade-offs are.

- State what a change rests on: the units, the tolerance, whether a face is flat, whether a body is closed. Where one is
  uncertain, check it in the code or ask.
- When a request can be read two ways, set out both rather than picking one quietly. "Make this body closed" can mean
  welding a crack or filling a hole, and the two change the volume very differently.
- If there is a simpler way, say so, and push back where it is warranted.
- When something is unclear, stop, name what is unclear, and ask.
- For a feature you are not familiar with, don't write it from nothing: search GitHub for open-source projects and
  compare their ideas before you start.

### 2. Simplicity first

The least code that solves the problem, and nothing speculative.

- No features, options, overloads or abstractions beyond what was asked for, and no configurability nobody requested.
- No handling for states that cannot happen. Near-degenerate geometry is not one of them: slivers, near-coincident
  faces and faces a hair off flat come out of real models every day, and coping with them is this library's job.
- If 200 lines could be 50, rewrite them. If a senior engineer would call it overcomplicated, simplify it.

### 3. Surgical changes

Touch only what you must, and clean up only your own mess.

- Don't "improve" the code, comments or formatting next to your change, and don't refactor what isn't broken.
- Match the style around you, even where you would write it differently.
- Mention dead code you notice; don't delete it unasked. Remove only what your own change left unused.
- Every changed line should trace back to the request.

### 4. Goal-driven execution

Say what success is, then loop until it is verified.

- "Fix the bug" means a test that fails without the fix, then the fix that makes it pass.
- "Make it faster" means timings before and after on the same inputs, and the results shown unchanged.
- "Make it robust" means a test or a fuzz run over the inputs that broke it.
- For work in several steps, write the plan with a check for each: `1. [step] -> verify: [check]`.

These habits are working when diffs carry fewer needless changes, fewer rewrites come from over-building, and
clarifying questions come before the code rather than after the mistake.

## Part two: this repository

### Layout

| Path | What it holds |
|---|---|
| `src/GeometryHelper` | the core library: 2D and 3D geometry, booleans, meshing, clash, arranging, packing |
| `src/GeometryHelper.TeklaConvert`, `.CadConvert`, `.IfcConvert` | the bridges to Tekla Structures, AutoCAD and IFC (xBIM) |
| `tests/` | the xUnit suites, net48 |
| `benchmarks/` | the code-built benchmark suite, net48: timings and the approved result signatures |
| `examples/` | console and plugin samples for Tekla and AutoCAD |
| `src/GeometryHelper/docs/` | the hand-written guides; `docfx.json` at the root builds them, with the API reference, into the docs site |
| `CHANGELOG.md` | the full release notes, newest first |
| `Directory.Build.props` | the one version all four packages share (`GeometryHelperVersion`), and `TeklaVersion` |

The libraries target netstandard2.0 and ship together under one version. TeklaConvert is built once per Tekla version
(`-p:TeklaVersion=2020`, `2025` or `2026`; 2020 when not given) and packed as `GeometryHelper.TeklaConvert.{year}`.

### Build and verify

After every change, build from scratch and run every suite:

```bash
dotnet build GeometryHelper.slnx -c Release -warnaserror --no-incremental
for v in 2025 2026; do
  dotnet build tests/GeometryHelper.TeklaConvert.UnitTest/GeometryHelper.TeklaConvert.UnitTest.csproj -c Release -warnaserror --no-incremental -p:TeklaVersion=$v
done
dotnet test tests/GeometryHelper.UnitTest/GeometryHelper.UnitTest.csproj -c Release --no-build
dotnet test tests/GeometryHelper.IfcConvert.UnitTest/GeometryHelper.IfcConvert.UnitTest.csproj -c Release --no-build
for v in 2020 2025 2026; do
  dotnet test tests/GeometryHelper.TeklaConvert.UnitTest/GeometryHelper.TeklaConvert.UnitTest.csproj -c Release --no-build -p:TeklaVersion=$v
done
```

- `--no-incremental` is not optional. Analyzers run only when the compiler runs, so an incremental build of an
  unchanged tree prints 0 errors over an analyzer error that CI then catches. Read the counts.
- `dotnet test --no-build` and `dotnet pack --no-build` need the same `-p:TeklaVersion` as the build, or they run the
  wrong output folder.
- A change to a path the benchmarks time is checked by them too: `dotnet run -c Release --project
  benchmarks/GeometryHelper.Benchmarks -- --profile full`. It exits 1 when a result differs by a bit from the signature
  approved for it in `benchmarks/baselines/`, and writes its timings to `artifacts/benchmarks/`.
- Report what happened. A suite skipped or a test failing is said plainly, with the output.
- Before a commit, `dotnet csharpier check .` must pass (the repo's CSharpier, `dotnet-tools.json`; run
  `dotnet tool restore` once on a new machine).

### Tests

- A fix comes with a test shown to fail without it.
- Pass a `Tolerance` explicitly. New tests never set `Tolerance.Global`: it is process-wide, and the assemblies run
  their tests one at a time only because a few old tests still change it.
- The xUnit analyzers run under `-warnaserror`: `Assert.Contains(items, p)`, not `Assert.True(items.Any(p))`;
  `Assert.Equal(a, b)`, not `Assert.True(a == b)`; `Assert.Empty(list)`, not `Assert.Equal(0, list.Count)`.
- Name a test the way its file does. Newer files name each one as a sentence:
  `ACornerOfTheTopMovedThreeThousandths_IsWeldedBack`.
- Geometry from the maintainer's real projects (models, dumps, report cases) never goes into the repository. Build a
  body in code that shows the same thing.

### Geometry

- Units are millimetres: the maintainer builds Tekla Structures tools. Don't propose precision fixes that matter only
  in metres.
- Coordinates are never compared with `==`; every comparison goes through a `Tolerance`. `Tolerance.Default` is 1E-3
  for points and planes and 1E-5 for vectors.
- Names carry their dimension as a digit: `GeoPoint3`, `GeoFace2`, `ProjectToFace2`. Search with `[A-Za-z0-9]+`, since
  a letters-only pattern finds none of them, and read `docs/*.md` before saying a member is missing.
- New code gives every sort a full tie-break, and lets no result follow the enumeration order of a `Dictionary` or
  `HashSet`.
- Two speed traps that have cost real time. A sort-and-sweep along a fixed axis goes quadratic on bodies thin or long
  in that axis, so sweep the axis with the fewest pairs. A `long` key built as `(a << 32) | b` collides badly in a
  `Dictionary` without a comparer of its own.

### Code and docs

- LF line endings everywhere (`.gitattributes`). Write new files with LF.
- Every text file is UTF-8 without a BOM (`.editorconfig`). CSharpier reads UTF-8 and turns any other byte into U+FFFD,
  as a stray cp1252 "°" in a test once showed.
- C# and XML are formatted by CSharpier: width 120, four spaces, LF (`.csharpierrc.json`). The whole repo was formatted
  once (listed in `.git-blame-ignore-revs`, so `git blame` skips it), and every change keeps it formatted: a hook in
  `.claude/settings.json` formats each C# or XML file Claude writes, and VS Code formats them on save
  (`.vscode/settings.json`). `.editorconfig` sets LF everywhere and two spaces for JSON.
- Every public member carries XML documentation. The API reference is generated from it, and the `-warnaserror` build
  fails without it (CS1591).
- Prose in XML docs, guides and the changelog is plain English with measured examples: "a box 100 by 200 by 300 with
  its top left out is closed by a face of 20 000 square units". Match the voice and comment density of the file.
- A change to public behaviour updates its guide in `src/GeometryHelper/docs/` and the changelog.
- Argument checks go through `Guard` (`src/GeometryHelper/Internal/Guard.cs`).
- Logging goes through `GeometryHelperLog`, which never throws. The bridges log Warn for a caught exception, one
  aggregated Debug line for expected skips, and one Info summary per public call.
- No `[Obsolete]` forwarders. A renamed or removed public member is a breaking change, written up as one, with a major
  version bump.
- `GeometryHelper.IfcConvert` stays netstandard2.0, though the xBIM geometry engine is .NET Framework only. That is a
  deliberate choice; don't propose net48.
- The vendored Clipper2 in `src/GeometryHelper/Internal/Clipper` keeps its notice in `THIRD-PARTY-NOTICES.md`.

### Git and releases

- Commit only once the full verify is green. The lead agent decides when to commit, push, tag and release, unless the
  maintainer says otherwise.
- A release is a version bump commit (full verify, benchmarks, docfx with 0 warnings), then `git tag vX.Y.Z`, the tag
  pushed, and `gh release create`. Publishing the release runs `release.yml`, which pushes the packages to NuGet and
  cannot be taken back, so watch that run until it is green and report the outcome.
- Commit messages: a summary line in plain words, then a body saying what changed and why, with the tests and numbers
  behind it, ending with the `Co-Authored-By:` trailer.
- Entries go under `## Unreleased` in `CHANGELOG.md`, marked **NEW.**, **FIXED.**, **CHANGED.** or **BREAKING.**
- `PackageReleaseNotes` carries the latest release only, with the link to the changelog. Replace it on a version bump,
  don't stack it. The build fails past NuGet's 35 000-character limit.
- Don't stage anything under `examples/` without asking.

### Working with the maintainer

- Reply in Vietnamese. Code, comments, docs and commit messages stay in English.
- Anything that talks to a running Tekla Structures needs the maintainer's go-ahead first.
- When several agents share a task, only one builds in the repository at a time, since they share `bin` and `obj`. The
  others draft outside it, and the lead merges, verifies and commits.

### Usage limits

- Check the usage by reading the OAuth access token (`claudeAiOauth.accessToken`) of `~/.claude/.credentials.json` and
  sending it to `GET https://api.anthropic.com/api/oauth/usage` with the headers `Authorization: Bearer <token>` and
  `anthropic-beta: oauth-2025-04-20`. The answer gives the percent used of the 5-hour session and of the week. Never print,
  log or copy the token.
- Watch it in the background through a long task, every 5 minutes, and wake at 90 percent.
- At 90 % of the session, launch no agent and wait for the reset. At 95 % of the week, stop every agent and tell the
  maintainer to switch accounts.

## graphify

This project has a knowledge graph at graphify-out/ with god nodes, community structure, and cross-file relationships.

Rules:
- When graphify-out/graph.json exists, use the graph before your first grep, search or source-file read for a codebase question, and put this rule in every subagent prompt that explores code. For a precise structural lookup, run a terse `file:line` command — `graphify def NAME`, `graphify callers NAME` / `graphify callees NAME` (add `--depth 3` for callers of callers), `graphify chain FROM TO`, `graphify importers FILE`, `graphify tests NAME`, or `graphify outline FILE`; `callers` already cross-checks with rg, so do not grep again to confirm. Use `graphify query "<question>"` for a broad question about how a feature spans files. Read raw files only for the lines these commands point to. Use `graphify path "<A>" "<B>"` for relationships and `graphify explain "<concept>"` for focused concepts. When the answer is under a Markdown heading, `graphify section "<heading>"` prints that section's text, so the .md need not be opened. These return a scoped subgraph, usually much smaller than GRAPH_REPORT.md or raw grep output.
- If graphify-out/wiki/index.md exists, use it for broad navigation instead of raw source browsing.
- Read graphify-out/GRAPH_REPORT.md only for broad architecture review or when query/path/explain do not surface enough context.
- After modifying code, run `graphify update .` to keep the graph current (AST-only, no API cost).
- A committed graphify-out/graph.json is rewritten whole on every build, so a large diff to it in a pull request is expected. Do not flag it as churn or suggest skipping the graph rebuild or its hooks.

### The graph in this repository

- It is built from the main checkout (`D:\GitHub\GeometryHelper\graphify-out\graph.json`, not committed).
  Worktrees under `.claude/worktrees/` are not in it; an agent in one passes
  `--graph D:/GitHub/GeometryHelper/graphify-out/graph.json` and reads the graph of `main`, not of its own edits.
- Only the lead runs `graphify update .`, in the main checkout after a merge. Agents in worktrees never do.
- Callers are a floor: confirm with `rg` using `[A-Za-z0-9]+` patterns before saying a public member is unused.
  Renames of public members stay the maintainer's decision. Decide only from the source.
