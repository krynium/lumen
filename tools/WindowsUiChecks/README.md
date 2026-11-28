Run the native Windows layout checks from the repository root.

```powershell
dotnet run --project tools/WindowsUiChecks -c Release -- dist/windows-ui-checks
```

To measure input-to-display latency, use an unlocked Windows desktop on the display you want to test.

```powershell
dotnet run --project tools/WindowsUiChecks -c Release -- --latency dist/windows-ui-checks/latency.csv
```

The probe dispatches a terminal text-input event, sends it through ConPTY to an echo process, and waits for the echoed cell to change color in the composited desktop image. For a focused run, append `--effects none,rain,glasswater-cove+rain` to select specific configurations.

The benchmark uses the desktop's session broker. It covers no effect, every bundled plugin, and Glasswater Cove stacked with Rain. Each configuration runs three workloads. The typing workload echoes one character. Scrolling writes 32 lines before the echo. A split-pane run types in one pane while its neighbor writes 16 lines roughly every 16 ms. Each workload discards 10 warm-up inputs and records 100 samples. The raw CSV preserves each sample and the adjacent .summary.csv contains p50, p99 and the capture method.

These timings include desktop readback and OS scheduling. Keyboard hardware and physical panel response are outside the measurement. When the desktop is in use, pass `--window-latency` to sample the window surface with PrintWindow. Keep window-surface results separate from desktop-pixel results. Compare runs on the same display, power mode, and desktop capture configuration. The benchmark is an explicit local run because hosted CI desktops and GPUs vary. Save the summary next to each tested build. Compare two summaries with:

```powershell
./tools/WindowsUiChecks/Compare-Latency.ps1 -Baseline path/to/previous.summary.csv -Current path/to/current.summary.csv
```

Pass `-MaxP50IncreaseMs` or `-MaxP99IncreaseMs` to fail the comparison when a matching scenario exceeds that increase. Window-surface mode leaves the benchmark window inactive and uses Lumen’s background animation cadence. Desktop mode measures the active window.

The restart check uses an isolated configuration and reads the reopened desktop through Windows UI Automation. It exercises a live process and a second process that exits while the desktop is closed.

```powershell
dotnet build MyConsole -c Release
dotnet run --project tools/WindowsUiChecks -c Release -- --restart ./MyConsole/bin/Release/net11.0/MyConsole.exe
```
