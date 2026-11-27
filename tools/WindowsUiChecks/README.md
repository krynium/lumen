Run the native Windows layout checks from the repository root.

```powershell
dotnet run --project tools/WindowsUiChecks -c Release -- dist/windows-ui-checks
```

To measure input-to-display latency, use an unlocked Windows desktop on the display you want to test.

```powershell
dotnet run --project tools/WindowsUiChecks -c Release -- --latency dist/windows-ui-checks/latency.csv
```

The probe dispatches a terminal text-input event, sends it through ConPTY to an echo process, and waits for the echoed cell to change color in the composited desktop image. The scrolling workload emits 32 lines before changing the cell. Each workload discards 10 warm-up inputs and records 100 samples per effect. The console reports the median and 99th percentile. The CSV preserves each sample.

These timings include desktop readback and OS scheduling. Keyboard hardware and physical panel response are outside the measurement. When the desktop is in use, pass `--window-latency` to sample the window surface with PrintWindow. Keep window-surface results separate from desktop-pixel results. Compare runs on the same display, power mode, and desktop capture configuration. The benchmark is an explicit local run because hosted CI desktops and GPUs vary.
