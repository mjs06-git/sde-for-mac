# SDE for Mac

Read [CONTRIBUTING.md](CONTRIBUTING.md) before changing anything. Its rules decide what a change may touch, and they
apply to agents the same as to people. These are the additions for agent work:

- If a change touches `src/Sde.Calculation`, `src/Sde.Data/Seed` or the export formats, the answer-key tests must run
  rather than skip. They need `extracted/`, `decomp/` and `reference/OriginalCalc/` (made by
  `tools/answer-key/setup.sh`). If those folders are missing, stop and say so instead of changing that code.
- Nothing from `extracted/`, `decomp/` or `reference/OriginalCalc/` goes into a commit.
- `dotnet build Sde.sln` and `dotnet test Sde.sln` must both pass before you commit. On macOS the UI tests rewrite
  `docs/screenshots/`; run `git restore docs/screenshots` unless the UI was meant to change.
- Keep each commit to 1,000 changed lines or fewer, and the whole pull request to 2,500.
- Pull request descriptions have two sections, "What changed and why" and "How it was tested", and no checklist.
- Agent tasks come from `tools/factory/run.sh`; see [tools/factory/README.md](tools/factory/README.md).
