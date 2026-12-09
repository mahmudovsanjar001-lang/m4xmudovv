---
name: windows-perf-test
description: Measure and compare the real startup time, RAM and CPU of the m4xmudovv Windows (WPF) build on a Windows machine, then produce a signed-off performance report. Use when asked to test, benchmark or verify m4xmudovv performance on Windows, or to compare an old build with a new one.
---

# Windows performance test for m4xmudovv

The app is WPF; it can only be measured on **real Windows 10/11**. A Linux host can build and
analyse results, but must never invent runtime numbers.

## What you need

- A Windows 10/11 x64 machine (physical, VM, or a `windows-latest` GitHub runner).
- A published build: `dotnet publish src/m4xmudovv/m4xmudovv.csproj -c Release -r win-x64 --self-contained true -o publish`.
- The repository, so `tests/windows_perf_smoke.ps1` is available.

## Run it

```powershell
# close any running copy first, then:
powershell -ExecutionPolicy Bypass -File tests\windows_perf_smoke.ps1 `
  -ExePath publish\m4xmudovv.exe -IdleSeconds 30 -OutputDir artifacts\perf\new

# login scenario (start with Windows, hidden to tray):
powershell -ExecutionPolicy Bypass -File tests\windows_perf_smoke.ps1 `
  -ExePath publish\m4xmudovv.exe -StartupMode -IdleSeconds 30 -OutputDir artifacts\perf\new-startup
```

Run the same commands against the old build and write to `artifacts\perf\old` and
`artifacts\perf\old-startup`. Each run writes `report.json` and `report.md`.

Without a Windows machine, run the **Windows performance smoke** workflow
(`.github/workflows/windows-perf.yml`) from the Actions tab, then download the
`windows-perf-report` artifact and analyse it here.

## What the report means

| Metric | Better when |
| --- | --- |
| `readyMs` | lower (time to a usable window / tray start) |
| `workingSetMB`, `privateMB` | lower (RAM) |
| `cpuPercentOfOneCore` | lower (idle CPU) |
| `threads`, `handles` | lower, and stable across samples |
| `exitedEarly`, `closedGracefully` | `false` / `true` |

A regression is a repeatable change larger than ~10% on the same machine. Run each build twice:
cold (first launch after sign-in/reboot) and warm. Report medians, not a single sample.

## Produce the final report

Write `artifacts/perf/comparison.md` with:

1. Machine + Windows build + CPU count.
2. Old vs new table for normal and `--startup` mode, with the raw JSON paths.
3. Verdict per axis: startup / RAM / CPU / stability (improved, unchanged, regressed).
4. Anything that looked wrong (crash, missing window, high idle CPU) with the log excerpt.
5. Explicit statement if any measurement was not possible on this host.

## Safety

- The script only starts/closes the app; it never deletes the library or settings.
- Do not run it while the user is actively using m4xmudovv; use `-StopExisting` only when the user agrees.
- Never push, tag or release from this skill. Deliver results locally.
