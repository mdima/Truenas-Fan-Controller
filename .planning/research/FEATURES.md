# Feature Research

**Domain:** NAS Fan Controller / Hardware Monitoring Web Dashboard — Linux hwmon/sysfs PWM control reliability
**Researched:** 2026-03-03 (v1.0 product feature landscape); updated 2026-07-04 (v1.2 startup/power-cycle reliability)
**Confidence:** HIGH for v1.0 feature landscape (grounded in live project requirements + ecosystem survey); MEDIUM-HIGH for v1.2 hwmon/PWM technical findings (kernel.org official docs + kernel driver source code, cross-verified across independent fetches)

---

## v1.2 Milestone: Startup Reliability & Power-Cycle Resilience

**Scope:** hwmon/PWM control semantics, the EBUSY startup crash loop, and expected behavior across QNAP host power cycles. This section informs the v1.2 requirements/roadmap directly; the v1.0 product feature landscape below is preserved as background context.

### Summary

The current codebase has one concrete, root-caused bug and one class of gap:

1. **The EBUSY crash-loop bug is a write-ordering bug, not a hardware fault.** `HardwareStartupValidator.ProbePwmPath` (src/NasFanController/Hardware/HardwareStartupValidator.cs:181-220) reads `pwmN` and writes the same value back to verify write access — but this happens **before** `SafetyLifecycleService.OnApplicationStarted` sets `pwmN_enable=1` (src/NasFanController/Services/SafetyLifecycleService.cs:43-61). `SafetyLifecycleService`'s callback is wired to `IHostApplicationLifetime.ApplicationStarted`, which the .NET generic host fires only after every `IHostedService.StartAsync` (including `HardwareStartupValidator`'s) has already returned. So the probe writes `pwmN` while the fan is still in automatic/thermal-cruise mode. On it87-family chips (the ITE IT8721F on the QNAP TS-469L is IT87 family) the driver's `pwm_store` path checks the auto-mode bit (`pwm_ctrl[nr] & 0x80`) and returns `-EBUSY` for any manual `pwmN` write while that bit is set — this is intentional driver behavior, not a hardware failure.
2. **That EBUSY surfaces as an uncaught exception, not a handled error.** `SshSysfsReader.WriteAsync` runs `printf '%s' 'value' > path` over SSH and throws `InvalidOperationException` on non-zero exit (src/NasFanController/Hardware/SshSysfsReader.cs:38-45). `ProbePwmPath`'s catch clauses only handle `UnauthorizedAccessException` and `IOException` (lines 211-219) — `InvalidOperationException` is not caught, so it propagates out of `HardwareStartupValidator.StartAsync`. An unhandled exception thrown from `IHostedService.StartAsync` is fatal to the .NET generic host: the process exits. Docker's restart policy then restarts the container, which repeats the same probe, in the same order, against a fan that's still in auto mode — a genuine crash loop, not a one-off crash.
3. **Nothing re-establishes manual mode or re-validates hardware paths after a host power cycle.** `SafetyLifecycleService.OnApplicationStarted` runs exactly once, at process start. `SshConnectionManager.BeginRetryLoopAsync` (src/NasFanController/Infrastructure/SshConnectionManager.cs:112-158) already reconnects SSH with backoff and raises `ConnectionStateChanged`, but no subscriber re-writes `pwmN_enable=1` or re-probes hwmon paths on that event. Combined with hwmon index renumbering on reboot (the user's observed hwmon0 → hwmon7 shift), a successful SSH reconnect after a QNAP power cycle can silently leave the app reading/writing paths that belong to a different chip or don't exist at all — `MonitoringService.SampleAsync` (src/NasFanController/Services/MonitoringService.cs:69-111) already tolerates this gracefully (catches all exceptions, skips the sample, no crash), but manual fan control is simply broken after reboot, silently, until the container is manually restarted.

### hwmon / PWM Semantics

Per the Linux kernel's hwmon sysfs-interface specification and driver-specific documentation:

| Attribute | Meaning | Access | Notes |
|---|---|---|---|
| `tempN_input` | Measured temperature, millidegrees Celsius | read-only | e.g. `45000` = 45.0°C |
| `fanN_input` | Measured fan speed, RPM | read-only | Tachometer reading; 0 if fan is stopped or has no tach wire |
| `pwmN` | PWM duty cycle, integer 0-255 | read-write, **but write is conditionally rejected** | 0 = no drive signal (fan typically stops); 255 = full speed. Only writable when the chip is in a mode that permits open-loop/manual control |
| `pwmN_enable` | Fan speed control **mode** selector | read-write | Values are optional/driver-defined; not guaranteed to exist (Pitfall 2 in prior research). Generic meaning: 1 = manual (write `pwmN` directly), 2 = automatic/closed-loop (chip drives PWM itself based on temperature or fan speed target) |

`pwmN_enable` mode numbering is **driver-dependent**, confirmed across two different chip families:

- **nct6775 / nct67xx family** (Nuvoton Super I/O, common on many desktop/server boards): 0 = fan control disabled (fan forced to max speed), 1 = manual, 2 = "Thermal Cruise" (temperature-target closed loop), 3 = "Fan Speed Cruise" (RPM-target closed loop), 4 = "Smart Fan III" (older chips only), 5 = "Smart Fan IV" (multi-point PWM/temperature curve).
- **it87 family** (ITE Super I/O — this is the chip family on the QNAP TS-469L, IT8721F): the driver's public documentation states support is effectively limited to manual mode (`pwmN_enable=1`) on current chips; older chip revisions (IT8705F ≤ rev F, IT8712F ≤ rev G) additionally support an automatic "Smart Guardian" mode with temperature/PWM trip points, but the driver does not document a stable numeric value across all chip revisions. Do not assume it87 exposes the same 0-5 enumeration as nct6775 — probe `pwmN_enable`'s current value and treat any non-1 value as "not manual" rather than pattern-matching against a specific automatic-mode number.

**Why writing `pwmN` returns EBUSY, and under what conditions:**
The it87 driver's PWM write path checks the automatic-mode bit in its internal `pwm_ctrl` register (bit 0x80). If that bit is set — i.e. the chip is currently in an automatic/closed-loop mode rather than manual mode — the duty-cycle register is treated as read-only, and the write handler returns `-EBUSY` ("device or resource busy") without touching hardware. This is not a transient condition, not a locking conflict with another process, and not specific to this app: **it is the driver's designed guard against writing to a register the chip's firmware is currently driving itself.** The only way to clear it is to first put the chip into manual mode via `pwmN_enable`.

This generalizes: **any write to `pwmN` while `pwmN_enable` indicates an automatic mode should be expected to fail**, and the failure is a deterministic, correct rejection — never something to retry-around or ignore.

### Correct Control Sequences

**Taking manual control (must be done in this order, every time):**

1. Read `pwmN_enable` (if the file exists — see Pitfall 2 in `.planning/research/PITFALLS.md`; some drivers omit it and PWM is then always writable).
2. If the current value is not the driver's "manual" value (1 on both it87 and nct6775), write `1` to `pwmN_enable` **and wait for that write to complete/succeed** before proceeding.
3. Only after step 2 succeeds (or the file doesn't exist), write the desired duty cycle to `pwmN`.
4. Any `pwmN` write attempted before step 2 completes should be expected to fail with EBUSY on it87/nct6775-family chips — this is not an error to suppress, it is a sequencing bug if it happens repeatedly.

There is no kernel-mandated delay between steps 2 and 3 — the mode switch is a synchronous register write the chip driver applies immediately. However, treat step 2 as a real fallible I/O operation: check its result (exit status of the write) before trusting that manual mode is active, rather than writing `pwmN_enable=1` and unconditionally writing `pwmN` immediately after regardless of whether the enable write succeeded.

**Handing control back (automatic mode):**

Write the driver's automatic-mode value to `pwmN_enable` (2 on both it87 and nct6775 for their basic automatic/thermal-cruise mode). No corresponding `pwmN` write is needed or meaningful once auto mode is active — the chip firmware now owns that register.

**Startup/probe-specific rule (the actual v1.2 bug):**

A read-back write-test of `pwmN` performed for validation/health-check purposes is still a `pwmN` write and is subject to the exact same EBUSY rule. A startup probe must either:
- perform its `pwmN` write-access check **after** manual mode has been established (i.e., after `pwmN_enable=1` has been confirmed), or
- skip the destructive/round-trip PWM write test entirely and rely on file permission bits / a `pwmN_enable` existence+writability check instead.

The current code order (probe `pwmN` for write access → later, on `ApplicationStarted`, set `pwmN_enable=1`) is backwards and is the direct cause of the reported EBUSY crash loop.

**Driver variation to account for:**

- Some drivers (QNAP MCU/EC-based, per prior pitfalls research) don't expose `pwmN_enable` at all — PWM is always live. In that case there is no mode to switch and no EBUSY risk from mode; skip the enable step but do not fail if it's simply absent.
- Some drivers use different automatic-mode numbers (3, 4, 5 = various "smart fan" curve modes on nct6775). Do not hardcode "if not 1 then it must be 2" — treat "not manual" as an opaque non-manual state that must be exited via `pwmN_enable=1`, and treat "restore" as writing back whatever automatic value was observed at startup (not always literally `2`) if the goal is to leave the system exactly as found.

### hwmon Device Numbering

`/sys/class/hwmon/hwmonN` index assignment is **not stable across reboots**. The kernel makes no ordering guarantee for hwmon device registration — the number reflects driver/module load order at boot, which varies run to run. hwmon devices have no `/dev` node, so udev's normal stable-symlink machinery doesn't apply to them by default. This is exactly the failure mode the user observed (hwmon0 → hwmon7).

Robust identification, in order of preference:
1. **Resolve by chip name, not index.** Read `/sys/class/hwmon/hwmon*/name` for every entry at startup/reconnect and match against the expected chip name (e.g. `it87`) rather than trusting a previously-recorded index.
2. **Resolve to the underlying device path, not the hwmon symlink.** `readlink -f /sys/class/hwmon/hwmonN` yields a path under `/sys/devices/...` tied to the physical/platform device, which is stable across reboots even when `hwmonN` is not. Store/compare against that device path, not the `hwmonN` string.
3. Environment-variable-configured absolute paths (the app's current approach via `Hardware__PwmPath` etc.) are correct as a *default/override* mechanism, but they encode a specific `hwmonN` index that can go stale on any reboot — they need to be re-validated (and, if stale, re-resolved via steps 1-2) rather than trusted forever.

### Power-Cycle Expected Behavior

The QNAP host disappearing and reappearing is a *normal, expected* event for a 24/7 background controller talking to a physically power-cycled NAS — not an exceptional condition to special-case defensively after the fact. Table-stakes behavior:

**When the host goes away (power off / network drop):**
- The SSH layer detects the disconnect (already implemented: `SshConnectionManager.OnErrorOccurred` sets `IsConnected=false`, fires `ConnectionStateChanged`, and starts a backoff retry loop) and the process **must not exit or throw** as a result.
- All hardware I/O consumers must treat "not connected" as a normal, silent-skip state, not an error to propagate (already implemented in `MonitoringService.SampleAsync`, which checks `IsConnected` before sampling).
- The UI must reflect "disconnected/reconnecting", not stale data presented as live (already implemented per v1.1 requirements — "Dashboard reconnecting banner").
- Retry should back off (already implemented — capped exponential backoff / fixed 60s retry) rather than hammering the host, since a full power-off can last minutes.

**When the host comes back (power on):**
On reconnect, the following must all happen — none of these currently happen automatically:
1. **Re-establish manual fan mode.** If the app intends to be actively controlling the fan (i.e. it was in manual mode before disconnect, or manual mode is the app's default operating mode), it must re-write `pwmN_enable=1` after reconnecting — the QNAP's BIOS/EC will have reset to its own default (typically automatic) mode on power-up, and the in-memory "we're in manual mode" assumption from before the outage is no longer true on the remote host.
2. **Re-validate hwmon paths before trusting them.** Because hwmon indices can renumber across a host reboot, a successful SSH reconnect does not guarantee `Hardware__PwmPath` still points at the right chip. Re-probe (re-run the equivalent of the existence/name check) before resuming reads/writes, and surface a clear, actionable error to the dashboard if the configured paths no longer resolve — never silently write to whatever now happens to live at that path.
3. **Never let hardware-probe failure crash the process**, at startup or on reconnect. Recoverable/expected failures (wrong path, EBUSY because still in auto mode, path temporarily unreadable) must be reported as UI-visible state, not unhandled exceptions.
4. **Surface state transitions in the UI**, not just connectivity: "reconnected, re-validating hardware," "reconnected, manual control restored," "reconnected, but hardware paths no longer valid — reconfigure" are distinct states a homelab operator needs to distinguish from a generic spinner.

### Table Stakes vs Anti-Features (v1.2)

**Table Stakes (must-have for correctness):**

| Feature | Why Expected | Complexity | Notes |
|---------|--------------|------------|-------|
| Set `pwmN_enable=1` before any `pwmN` write, including probe/health-check writes | Prevents deterministic EBUSY rejection by the driver | LOW | Root cause of the current crash loop; fix is reordering, not new infrastructure |
| Catch/handle all sysfs-write failure exception types (not just `UnauthorizedAccessException`/`IOException`) in startup validation | `InvalidOperationException` from EBUSY currently escapes uncaught and kills the host | LOW | `HardwareStartupValidator.ProbePwmPath` needs an additional catch clause (or a narrower non-mutating probe) |
| Non-fatal hardware probe failures, always surfaced to the dashboard | A homelab operator needs the app alive and reachable to diagnose hardware problems; a crash loop is undiagnosable from the UI | LOW-MEDIUM | Turn `HardwareStartupValidator`'s failure path into "stay running, show error" universally, not just for the SSH-connectivity branch it already handles this way |
| Actionable EBUSY / "still in automatic mode" error message | Generic IO exceptions are not actionable for a non-kernel-expert homelab user | LOW | Detect the specific EBUSY/"Device or resource busy" case and explain: "fan is in automatic mode; switch to manual before adjusting" |
| Reconnect handler re-applies manual mode (`pwmN_enable=1`) after every successful SSH reconnect | The remote EC/BIOS resets to its own default mode on power-up; the app's in-memory mode assumption is stale | MEDIUM | Subscribe to `ConnectionStateChanged` and re-run the manual-mode-set step, not just once at process start |
| Reconnect handler re-validates configured hwmon paths before resuming control | hwmon indices renumber across host reboots; a stale path can silently write to/read from the wrong (or a nonexistent) chip | MEDIUM | Re-run existence/name check on reconnect; surface a distinct error state if paths no longer resolve |
| Process never exits/crashes due to a hardware or SSH fault, ever | This is a 24/7 background service; a crash loop defeats the entire purpose | LOW-MEDIUM | Applies to both startup and steady-state paths; already true for `MonitoringService`, not yet true for `HardwareStartupValidator` |

**Nice-to-Have (differentiators beyond correctness):**

| Feature | Value Proposition | Complexity | Notes |
|---------|-------------------|------------|-------|
| Distinct UI states for "reconnecting" vs "reconnected, re-validating hardware" vs "reconnected, hardware invalid — reconfigure" | Faster operator diagnosis after an outage without reading logs | MEDIUM | Builds on the existing v1.1 reconnecting-banner pattern |
| Detect and warn on hwmon index change even when paths still happen to resolve correctly (chip name mismatch at a matching index) | Defends against a rare but confusing false-positive: same index, different chip, coincidentally still has similarly-named files | MEDIUM | Only worth it if `--detect`-style name verification is cheap to run on every reconnect |
| Record/restore the pre-outage `pwmN_enable` value exactly (rather than assuming "2" is always the right automatic value) | Some drivers (nct6775) have 4+ distinct automatic modes; blindly restoring "2" could pick the wrong automatic curve | LOW-MEDIUM | Only matters if the target driver ever exposes non-{1,2} states; it87 in practice only really supports manual vs its default |

**Anti-Features (do NOT do these):**

| Anti-Pattern | Why It Looks Reasonable | Why It's Wrong | Do Instead |
|---|---|---|---|
| Writing `pwmN` (including for a "verify write access" round-trip test) without first confirming `pwmN_enable` is in manual mode | Seems like a harmless read-then-write-same-value no-op | Deterministically rejected with EBUSY by it87/nct6775 drivers whenever the chip is in an automatic mode — exactly the current bug | Sequence `pwmN_enable=1` first; if only testing writability, check file permission bits or skip the round-trip write instead of performing a live PWM write |
| Silently retrying a `pwmN` write on EBUSY without changing anything | Feels resilient ("just try again") | EBUSY here is not transient — it will fail identically forever until mode is changed; retrying just delays the same crash | Detect EBUSY specifically and switch to manual mode (or report the actionable error) rather than blind retry |
| Hardcoding `pwmN_enable` automatic-mode value as universally `2` across all chip families | Works for it87 and nct6775's basic automatic mode | nct6775 has at least 4 distinct non-manual modes (2-5); a hardcoded restore-to-2 can silently change which automatic curve is active | Read and remember the value observed before switching to manual, if exact restoration matters; otherwise treat "2" as this project's chosen canonical automatic default (acceptable given it87 is the only in-scope chip) but document the assumption |
| Trusting a configured `hwmonN`-based path indefinitely across reboots without re-validation | Configuration was correct when set; changing it feels like unnecessary extra work | hwmon index assignment is not stable across reboots by kernel design; the user has already observed this (hwmon0 → hwmon7) | Re-validate (existence + chip name) on every reconnect after a disconnect, not only via the manual `--detect` CLI tool |
| Treating any hardware/SSH probe failure as fatal to the host process | Fail-fast feels "correct" for a misconfiguration | For a 24/7 unattended service, a crash becomes a crash loop under Docker's restart policy, which is strictly worse than staying up and showing an error | Hardware/SSH faults are always non-fatal: log, set UI-visible error state, keep serving the dashboard |

### Feature Dependencies (v1.2)

```
Non-fatal hardware probe failures (catch InvalidOperationException too)
    └──requires──> Actionable EBUSY error messaging
                       └──enables──> Operator can self-diagnose "fan is in auto mode" without logs

Fix probe ordering (pwm_enable=1 before pwm write-back test)
    └──eliminates──> The specific v1.2 EBUSY crash loop

Reconnect handler re-applies manual mode
    └──requires──> ConnectionStateChanged subscription (already exists) + the ordering fix above
                       └──prevents──> "Fan silently reverts to auto after every host reboot" regression

Reconnect handler re-validates hwmon paths
    └──requires──> Chip-name-based resolution logic (already exists in HwmonDetector, currently only invoked via --detect)
                       └──enables──> Surviving a host reboot even when hwmonN index changes, without manual container restart
```

**Dependency notes:**
- **Non-fatal probe failures require actionable EBUSY messaging to be useful:** simply not crashing is necessary but not sufficient — an operator staring at a generic "IO error" banner still can't self-serve a fix.
- **The ordering fix (manual mode before PWM write-back) eliminates the specific reported bug**, but is independent of the broader power-cycle resilience work — both are needed for v1.2's stated goal.
- **Reconnect handling reuses logic that already exists** (`HwmonDetector`'s name-based chip probing, `ConnectionStateChanged` event) rather than requiring new hardware-detection primitives — this is a wiring/lifecycle gap, not a missing capability.

### MVP Definition (v1.2 scope)

**Launch with (v1.2):**
- [ ] Reorder startup: set `pwmN_enable=1` (manual mode) before any `pwmN` write, including the write-access probe — eliminates the EBUSY crash
- [ ] Catch `InvalidOperationException` (or generalize the catch) in `HardwareStartupValidator.ProbePwmPath` so any sysfs write failure is reported to the dashboard, never left to crash the host
- [ ] Actionable, specific error message when a `pwmN` write is rejected because the chip is in automatic mode
- [ ] Re-apply manual mode (`pwmN_enable=1`) automatically whenever `ConnectionStateChanged` fires `true` (i.e., every reconnect, including post-power-cycle)
- [ ] Re-validate configured hwmon paths on reconnect (existence + chip name check), surfacing a clear UI error if they no longer resolve, instead of silently reading/writing wrong or missing files

**Add after validation (v1.x):**
- [ ] Distinct, named UI states across the reconnect lifecycle (reconnecting → hardware re-validating → manual mode restored / hardware invalid)
- [ ] Automatic re-resolution of a stale hwmon path by chip name (not just detection + error) so a reboot doesn't require editing `.env` or restarting the container manually

**Future consideration (v2+):**
- [ ] Exact-value restoration of whatever automatic mode number was observed pre-outage (matters only if a future chip/driver with multiple automatic modes is supported — not needed for the current it87-only scope)

### Sources (v1.2)

- [Linux kernel hwmon sysfs-interface documentation](https://docs.kernel.org/hwmon/sysfs-interface.html) — HIGH confidence, official kernel documentation, defines `pwmN`, `pwmN_enable`, `fanN_input`, `tempN_input` semantics
- [Linux kernel it87 driver documentation](https://docs.kernel.org/hwmon/it87.html) — HIGH confidence, official driver docs for the QNAP TS-469L's chip family (IT8721F/IT8758E); confirms manual-mode-only support on current chips and legacy "Smart Guardian" automatic mode on older revisions
- [it87.c driver source, drivers/hwmon/it87.c, torvalds/linux](https://github.com/torvalds/linux/blob/master/drivers/hwmon/it87.c) — HIGH confidence, canonical upstream source; confirms the `pwm_ctrl[nr] & 0x80` automatic-mode bit check that gates manual PWM writes
- Cross-search corroboration of it87 `set_pwm`/EBUSY behavior (aggregated from GitHub frankcrawford/it87 issue tracker and kernel doc mirrors) — MEDIUM confidence, corroborates the source-code finding above from a second angle
- [Linux kernel nct6775 driver documentation](https://docs.kernel.org/hwmon/nct6775.html) — HIGH confidence, official driver docs; confirms `pwm[1-5]_enable` mode enumeration 0-5 (disabled/manual/Thermal Cruise/Fan Speed Cruise/Smart Fan III/Smart Fan IV) — used here to demonstrate driver-dependent mode numbering, not because this chip is in scope for the QNAP TS-469L
- [Stable device path for Linux hwmon interfaces — joonas.fi (2021)](https://joonas.fi/2021/07/stable-device-path-for-linux-hwmon-interfaces/) — MEDIUM confidence (previously cited in `.planning/research/PITFALLS.md`), corroborated by Gentoo/Arch forum threads describing the same hwmonN renumbering behavior
- [Gentoo Forums — hwmon symlink targets changing on reboot](https://forums.gentoo.org/viewtopic-t-955576-start-0.html) — MEDIUM confidence, community corroboration of kernel's no-ordering-guarantee behavior for hwmon device registration
- [Controlling fan speed the right way — wejn.org (2021)](https://wejn.org/2021/11/controlling-fan-speed-the-right-way/) — LOW-MEDIUM confidence, single-source practitioner write-up; used only for general confirmation of the pwm_enable-then-pwm pattern on nct6775, not for it87-specific claims
- Codebase inspection (this repository): `src/NasFanController/Hardware/HardwareStartupValidator.cs`, `src/NasFanController/Services/SafetyLifecycleService.cs`, `src/NasFanController/Services/FanControlService.cs`, `src/NasFanController/Hardware/SshSysfsReader.cs`, `src/NasFanController/Infrastructure/SshConnectionManager.cs`, `src/NasFanController/Services/MonitoringService.cs`, `src/NasFanController/Detection/HwmonDetector.cs`, `src/NasFanController/Program.cs` — the exact hosted-service registration order and exception-handling gaps described above are read directly from source, not inferred
- `.planning/research/PITFALLS.md` (prior milestone research) — corroborates hwmon index instability and optional `pwmN_enable` existence as previously-identified risks

---

## v1.0 Product Feature Landscape (background, prior milestone)

**Domain:** NAS Fan Controller / Hardware Monitoring Web Dashboard
**Researched:** 2026-03-03
**Confidence:** HIGH (grounded in live project requirements + ecosystem survey of truefan, iDRAC, Netdata, SpeedFan, FanControl, Glances, and community NAS forums)

### Table Stakes (Users Expect These)

Features users assume exist. Missing these = product feels incomplete.

| Feature | Why Expected | Complexity | Notes |
|---------|--------------|------------|-------|
| Real-time temperature display | Core purpose of a monitoring dashboard; any hardware monitor shows this | LOW | Poll via `/sys/class/thermal/` or `psutil`; update every 2-3s is sufficient |
| Color-coded temperature status | Industry-standard UX in SpeedFan, TG Pro, iDRAC, and every homelab tool; raw numbers without color require mental work | LOW | Green < 50°C, orange < 70°C, red >= 70°C matches typical server thresholds |
| Current fan speed (RPM) display | Fan controller with no RPM readout is unusable; users cannot verify control input worked | LOW | Read from `/sys/class/hwmon/hwmon*/fan*_input` or `psutil.sensors_fans()` |
| Manual fan speed control | The defining feature of the project; without it this is just a monitor | MEDIUM | PWM slider 0-255; debounce 500ms before applying to avoid rapid sysfs writes |
| Minimum fan speed floor | Safety expectation from every fan control tool; fans stopping cold is a known failure mode | LOW | Enforce PWM >= 30 server-side; never trust client-sent values alone |
| Low fan speed warning | Mirrors SpeedFan, iDRAC, and QNAP's own DSM behavior; silently running at low speed risks hardware | LOW | Warn in UI when PWM < 40; banner or color change on the slider is sufficient |
| Auto-restore fan control on shutdown | Every serious fan control tool (Dell iDRAC Docker, fan2go, truefan) restores automatic mode on exit; crash-safety is expected | MEDIUM | Write `pwm1_enable=2` in SIGTERM/SIGINT handler and Docker STOPSIGNAL |
| Input validation and PWM clamping | Server-side enforcement is a baseline security and safety expectation | LOW | Clamp to [floor, 255]; reject out-of-range; 400 on invalid input |
| REST API for stats and control | Required for dashboard polling; implied by any web UI that isn't fully SSR | LOW | GET `/api/stats`, POST `/api/fan/pwm`, POST `/api/fan/restore` |
| Responsive, mobile-friendly UI | Phone access from a server room or couch is a stated use case; single-column layout at small widths is expected | LOW | CSS media queries; no framework required for this scope |
| Dark theme | Homelab dashboards default to dark; bright backgrounds on monitoring UIs cause eyestrain in dim server rooms | LOW | CSS custom properties; one theme is sufficient |
| Fan speed change logging with timestamps | Audit trail expected by any sysadmin-oriented tool; helps diagnose "when did I last change this?" | LOW | Server-side log to stdout / container log; no database needed |
| Configurable hardware paths | QNAP hwmon paths vary per-system and can shift on reboot; a hard-coded path is a non-starter | MEDIUM | Environment variables via `.env`; detection utility for initial setup |
| Hardware path detection utility | Setup friction is high if users must manually discover hwmon paths; companion script expected alongside the main app | MEDIUM | One-shot Python script that walks `/sys/class/hwmon/` and prints candidates |

### Differentiators (Competitive Advantage)

Features that set the product apart. Not required, but valuable.

| Feature | Value Proposition | Complexity | Notes |
|---------|-------------------|------------|-------|
| Debounced auto-apply slider | Fluid UX without extra "Apply" button click; most tools require explicit confirm; 500ms debounce is the right balance | LOW | JavaScript `setTimeout`/`clearTimeout` on `input` event; no extra UI chrome |
| On-demand restore-to-auto endpoint | Lets users recover from manual override without restarting the container; not present in most basic fan control scripts | LOW | `POST /api/fan/restore`; sets `pwm1_enable=2`; zero hardware risk |
| Polling-based live refresh with visible staleness indicator | Users know data is current; dashboards that silently go stale are frustrating | LOW | JS `setInterval` every 2-3s; timestamp on last update visible in UI |
| Per-endpoint structured JSON responses | Makes future integrations (Home Assistant, scripts, curl) trivial; raw text APIs are a dead end | LOW | FastAPI returns Pydantic models; consistent shape across all endpoints |
| Docker-native deployment with privileged access documented | The sysfs write requirement is non-obvious; documenting the privileged flag and volume mounts removes the most common setup failure | LOW | `compose.yml` with `privileged: true` and clear README section |
| Expose on port 8080 with no auth required | Homelab-appropriate; no TLS/auth friction for a trusted LAN tool; `localhost:8080` or NAS-IP:8080 just works | LOW | Intentional scope choice; document the trust assumption explicitly |
| CPU usage percentage display | Adds system context alongside temperature; makes it easier to correlate fan noise with workload | LOW | `psutil.cpu_percent(interval=None)` is non-blocking |

### Anti-Features (Commonly Requested, Often Problematic)

Features that seem good but create problems.

| Feature | Why Requested | Why Problematic | Alternative |
|---------|---------------|-----------------|-------------|
| Historical data charting / time-series storage | Users often ask "show me temperature over the last hour"; looks impressive in demos | Requires a database (SQLite/InfluxDB) and a charting library, multiplying container size and complexity; the project's value is real-time, not forensics | If needed post-MVP, expose the `/api/stats` endpoint to Prometheus and use Grafana for historical charts — zero changes to this codebase |
| Automatic fan curves / PID controller | Sounds like the natural next step after manual PWM; prevents overheating automatically | High complexity, hardware-specific tuning required, wrong curve = hardware damage; the QNAP TS-469L's stock firmware handles automatic mode correctly when `pwm1_enable=2` | Restore automatic mode (`pwm1_enable=2`) when no longer in manual override; let the hardware controller handle curves |
| Multi-NAS / multi-host support | "What if I add another NAS?" is a common scope creep question | Requires agent architecture, per-host config, aggregation layer; doubles codebase complexity for a homelab-only tool | Single-host; deploy separate containers for separate hosts |
| User authentication | Security-conscious users reflexively want login screens | Adds sessions, password storage, and HTTPS requirements; homelab on a trusted LAN does not need this; it is complexity for zero security gain on a private network | Document that the app is designed for trusted LAN deployment only; use network-level controls (firewall rules) if needed |
| SNMP or IPMI integration | Enterprise-adjacent users want standards-based monitoring | The QNAP TS-469L and TrueNAS SCALE have direct hwmon/sysfs access that is simpler, faster, and more reliable than SNMP polling or IPMI for this use case | Direct sysfs / `psutil` reads are sufficient and already the chosen path |
| WebSocket / server-sent events for push updates | Real-time push sounds better than polling | Adds connection state management, reconnect logic, and CORS complexity; polling every 2-3s is indistinguishable from push at this cadence | `setInterval` polling via `fetch` is reliable, simple, and sufficient |
| Mobile app (iOS/Android) | "Can I get an app?" is a natural request for any dashboard | Entire separate codebase; the responsive web dashboard already works on mobile browsers | Dark-themed, mobile-responsive HTML dashboard loads correctly in mobile browser; add to home screen as PWA if desired |
| Notifications / alerting (email, webhook) | Users want to know when temperature is critical | Adds outbound network calls, config for credentials, and failure paths; out-of-scope for a display dashboard | Color-coded display and the low-fan warning are in-scope visual alerts; for proactive alerting, export metrics to Netdata/Grafana which already handle alerting |

### Feature Dependencies (v1.0)

```
[Hardware Path Detection Utility]
    └──required-before──> [Configurable Hardware Paths via .env]
                              └──required-before──> [Fan RPM Display]
                              └──required-before──> [Temperature Display]
                              └──required-before──> [PWM Slider Control]

[REST API (GET /api/stats)]
    └──required-before──> [Dashboard Polling / Live Refresh]
                              └──enhances──> [Color-coded Temperature Display]
                              └──enhances──> [Fan RPM Display]
                              └──enhances──> [CPU Usage Display]

[REST API (POST /api/fan/pwm)]
    └──required-before──> [PWM Slider Control]
                              └──requires──> [Minimum Fan Speed Floor (server-side)]
                              └──requires──> [Input Validation / PWM Clamping]
                              └──enhances──> [Debounced Auto-Apply]
                              └──triggers──> [Fan Speed Change Logging]

[REST API (POST /api/fan/restore)]
    └──required-before──> [On-Demand Restore-to-Auto Endpoint]

[Auto-Restore on Container Shutdown]
    └──independent-of──> [On-Demand Restore Endpoint]
    └──both-write──> [pwm1_enable=2]

[Low Fan Speed Warning]
    └──requires──> [PWM Slider Control]
    └──enhances──> [Fan RPM Display]

[Minimum Fan Speed Floor]
    └──conflicts-with──> [Full range 0-255 slider without floor]
```

### MVP Definition (v1.0)

**Launch with (v1):**
- [ ] Real-time CPU temperature with color coding (green/orange/red thresholds) — core value prop
- [ ] CPU usage percentage display — low-cost context alongside temperature
- [ ] Fan RPM display — verification that fan control is working
- [ ] PWM slider (0-255) with debounced auto-apply and minimum floor enforcement — the defining feature
- [ ] Low fan speed warning in UI — safety signal to the user
- [ ] Auto-restore fan to automatic mode on container shutdown — safety net
- [ ] On-demand restore-to-auto API endpoint — manual recovery without restart
- [ ] REST API (GET /api/stats, POST /api/fan/pwm, POST /api/fan/restore) — enables the dashboard
- [ ] Fan speed change logging to stdout — audit trail via container logs
- [ ] Hardware path detection utility — setup enabler
- [ ] Configurable hardware paths via .env — makes the project reusable
- [ ] Dark-themed, mobile-responsive single-page dashboard — expected baseline UX
- [ ] Docker container with privileged access and documented compose config — deployment story

**Add after validation (v1.x):**
- [ ] Expose `/api/stats` in a Prometheus-compatible format — enables Grafana integration without changing the core; add when users want historical data
- [ ] Persist last-applied PWM across container restarts — add if users report losing their preferred setting after restarts
- [ ] Health check endpoint (`/healthz`) — add when deploying alongside uptime monitors like Uptime Kuma

**Future consideration (v2+):**
- [ ] Automatic fan curve (temperature-to-PWM mapping) — defer; the QNAP hardware's automatic mode is the safe fallback; introduce only if users report the automatic mode is insufficient
- [ ] Multi-sensor support (disk temperatures, GPU) — defer; CPU temp is the primary concern; disk temps via `psutil` are addable but increase complexity for limited gain on v1
- [ ] WebSocket push instead of polling — defer; 2-3s polling is indistinguishable from push at this scale; only revisit if server-side load becomes an issue

### Feature Prioritization Matrix (v1.0)

| Feature | User Value | Implementation Cost | Priority |
|---------|------------|---------------------|----------|
| Temperature display with color coding | HIGH | LOW | P1 |
| Fan RPM display | HIGH | LOW | P1 |
| PWM slider with debounce and floor | HIGH | LOW | P1 |
| Auto-restore on shutdown | HIGH | LOW | P1 |
| REST API (stats + fan control) | HIGH | LOW | P1 |
| Hardware path detection utility | HIGH | MEDIUM | P1 |
| Configurable paths via .env | HIGH | LOW | P1 |
| Docker deployment with privileged docs | HIGH | LOW | P1 |
| Low fan speed warning | MEDIUM | LOW | P1 |
| CPU usage display | MEDIUM | LOW | P1 |
| Fan speed change logging | MEDIUM | LOW | P1 |
| On-demand restore-to-auto endpoint | MEDIUM | LOW | P1 |
| Dark theme + mobile responsive | MEDIUM | LOW | P1 |
| Prometheus metrics endpoint | LOW | LOW | P2 |
| Persist last PWM across restarts | LOW | LOW | P2 |
| Health check endpoint | LOW | LOW | P2 |
| Automatic fan curves | MEDIUM | HIGH | P3 |
| Multi-sensor (disk, GPU temps) | MEDIUM | MEDIUM | P3 |
| Historical charting (built-in) | LOW | HIGH | P3 — anti-feature |

### Competitor Feature Analysis (v1.0)

| Feature | truefan (Flask/Docker) | iDRAC / IPMI | Netdata | This Project |
|---------|------------------------|--------------|---------|--------------|
| Temperature display | Yes — Chart.js graphs | Yes — per-sensor readings | Yes — per-second, with history | Yes — real-time, no history |
| Fan RPM display | Yes — live graphs | Yes | Yes | Yes — current value only |
| Fan control (PWM) | Yes — slider + profiles | Yes — via IPMI raw commands | No (monitor only) | Yes — slider, no profiles |
| Fan profiles | Yes — Silent/Cool/Aggressive | Configurable via BMC | N/A | No — manual only (scope decision) |
| Color-coded thresholds | Limited | Yes — status indicators | Yes — per alert level | Yes — green/orange/red |
| Auto-restore on exit | Not documented | BMC handles it | N/A | Yes — SIGTERM handler |
| Minimum fan floor | Not documented | Hardware-enforced | N/A | Yes — PWM >= 30 |
| Dark mode | Yes — persisted via localStorage | No | Yes | Yes — default dark |
| Mobile responsive | Planned | No (desktop BMC web UI) | Yes | Yes |
| Docker deployment | Yes | N/A | Yes | Yes |
| Historical charts | Yes — Chart.js | Yes — via IPMI | Yes — full history | No — explicitly out of scope |
| CSV export | Yes | Limited | Via Prometheus | No |
| Multi-host | No | Per-BMC | Yes — centralized | No — single host only |
| Authentication | No | Yes | Yes | No — LAN trust model |
| Hardware path config | lm-sensors based | BMC-native | lm-sensors plugin | Yes — .env + detection utility |

### Sources (v1.0)

- [truefan — Fan control app for TrueNAS Community Edition](https://github.com/Rocketplanner83/truefan)
- [TrueNAS Community: Feature Request for Native Fan Control](https://forums.truenas.com/t/closed-feature-request-native-fan-control-in-truenas-scale/47130)
- [Flashstor TrueNAS Fan Control](https://github.com/bernmc/flashstor-trueNAS-fancontrol)
- [Dell iDRAC Fan Controller Docker](https://github.com/tigerblue77/Dell_iDRAC_fan_controller_Docker)
- [Fan Control (Windows) — getfancontrol.com](https://getfancontrol.com/)
- [SpeedFan — Temperature and Fan Monitoring](https://almico.com/speedfan.php)
- [TG Pro — Temperature Monitoring and Fan Control (macOS)](https://www.tunabellysoftware.com/tgpro/)
- [ArchWiki: Fan Speed Control](https://wiki.archlinux.org/title/Fan_speed_control)
- [ArchWiki: lm_sensors](https://wiki.archlinux.org/title/Lm_sensors)
- [fan2go — Dynamic Fan Speed Control Daemon](https://github.com/markusressel/fan2go)
- [Synology DSM: Fan Speed Modes](https://kb.synology.com/en-us/DSM/tutorial/What_type_of_fan_speed_modes_are_available_on_my_Synology_NAS)
- [QNAP TrueNAS Forum: Fan Control Discussion](https://forums.truenas.com/t/qnap-1282-fan-control/4377)
- [Netdata Homelab Monitoring](https://www.netdata.cloud/homelab/)
- [Glances via Netdata](https://www.netdata.cloud/tags/glances/)
- [Homelab Dashboard Tools Overview — ItsFoss](https://itsfoss.com/homelab-dashboard/)
- [Build a Homelab Dashboard Part 9: IPMI — Homelab Rat](https://www.homelabrat.com/ipmi-dashboard/)
- [IPMI Fan Control — Virtual Bytes](https://www.virtualbytes.io/dell-poweredge-ipmi-fan-control/)

---
*Feature research for: NAS Fan Controller Web Dashboard (QNAP TS-469L / TrueNAS SCALE / Docker) — v1.0 product landscape and v1.2 hwmon/PWM reliability*
*Researched: 2026-03-03 (v1.0); updated 2026-07-04 (v1.2)*
