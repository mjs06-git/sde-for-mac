---
name: verify
description: Test a change to SDE for Mac end to end - build, tests, off-screen renders of the windows, and the packaged app on a scratch database. Use before calling any change to this repo done, before opening a PR, and when asked to check or verify something here.
---

# Verify SDE for Mac

Run from the repository root of the checkout you changed. Start at step 1 and go as far as the change reaches. [CONTRIBUTING.md](../../../CONTRIBUTING.md) explains the test suites.

```bash
export DOTNET_ROOT=/opt/homebrew/opt/dotnet/libexec DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
```

## 1. Build and test (every change)

```bash
dotnet build Sde.sln -c Release -v q
dotnet test tests/<project you touched> -c Release --no-build
```

For UI tests in more than one class, name them after `all` and they run in four processes. Five classes take about 20 seconds this way and about 45 with `dotnet test --filter`:

```bash
python3 tools/ci_ui_tests.py all StyleGuard Accessibility ShellLayout   # every UI test whose full name contains one of these words
```

Run every test once, at the end, not after every edit:

```bash
dotnet test Sde.sln -c Release --no-build --filter "FullyQualifiedName!~Sde.App.Tests"   # all but the UI tests: half a minute
python3 tools/ci_ui_tests.py all                                                          # the UI tests: a minute and a half
```

The first line says no test matches the filter in Sde.App.Tests, which is what it is for. `dotnet test Sde.sln -c Release --no-build` runs the same tests, but the UI tests then share one process and take about four times as long.

The tests against FEMA's own engine skip themselves when `extracted/` is missing, and a new worktree does not have it. For a change to `src/Sde.Calculation`, `src/Sde.Data/Seed` or an export format, a skip is not a pass: say those tests did not run.

## 2. Look at it (anything on screen)

The snapshot tests draw the real windows off-screen, so nothing opens on the user's desktop:

```bash
dotnet test tests/Sde.App.Tests -c Release --no-build --filter "FullyQualifiedName~SnapshotTests"
```

A failure saves its render in `$TMPDIR/sde-snapshot-failures`. Open the PNG and look at it. If the change was meant to alter the UI, run it again with `SDE_ACCEPT_SNAPSHOTS=1`, look at every changed file in `tests/Sde.App.Tests/Baselines/`, and commit them. Check light, dark, and the 1100 by 680 minimum window.

Test runs on macOS can also rewrite `docs/screenshots/`. Restore those files unless the change was meant to alter them.

## 3. Run the packaged app (startup, packaging, menus, files, the map, the phone form)

```bash
tools/packaging/package_app.sh osx-arm64
tools/packaging/sign_app.sh osx-arm64
tools/packaging/smoke_app.sh osx-arm64
```

The smoke test checks that RanchFlood comes out at 75.0% and that the app stays up for 20 seconds with no exception in its log. It opens a window once.

To click through a feature yourself, use scratch data and a new instance:

```bash
R=$(mktemp -d)
open -n out/osx-arm64/SDE.app --env SDE_HOME="$R" --env SDE_DATABASE="$R/sde.sqlite"
```

- Never test on the user's own data in `~/Library/Application Support/SDE/`, or with the copy in `/Applications`.
- Tell the user before a window opens, and open it once instead of relaunching for each check. Repeated launches look like a crash.
- Quit only the copy you started: `pkill -f "$PWD/out/osx-arm64/SDE.app/Contents/MacOS/SDE"`.

## 4. Report

Say what you ran, what passed, what was skipped, and what you could not test.
