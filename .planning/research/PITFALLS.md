# Pitfalls Research

**Domain:** NAS fan controller web dashboard — Linux hwmon/sysfs PWM control from Docker on TrueNAS SCALE
**Researched:** 2026-03-03
**Confidence:** HIGH (multiple authoritative sources, real community post-mortems, kernel documentation)

---

## Critical Pitfalls

### Pitfall 1: Hardcoded hwmon Index Numbers Break After Every Reboot

**What goes wrong:**
Code that writes to `/sys/class/hwmon/hwmon2/pwm1` stops working after a reboot because the `hwmon2` index is no longer the fan controller chip — it may now be `hwmon0` or `hwmon4`. The kernel loads drivers in non-deterministic order, so the numbering shifts silently. The app writes to the wrong device and the user wonders why the fan speed is not changing.

**Why it happens:**
`/sys/class/hwmon/hwmonN/` entries are symlinks whose numbering depends on the order kernel modules are loaded at boot. There is no guarantee of ordering across boots. Developers test once, note the path, hardcode it, and ship — the path is correct on their next boot but wrong on the one after.

**How to avoid:**
Do not hardcode the `hwmonN` index. Instead, enumerate `/sys/class/hwmon/hwmon*/name` at startup to find which hwmon entry corresponds to the target chip (e.g., chip name `it87`, `f71869a`, or `qnap-ec`). Store only the resolved `/sys/devices/platform/.../hwmon/hwmonN/pwmX` full path (obtained via `readlink -f`) as the working path. Expose this via the `HWMON_PATH` environment variable so users can override if detection fails. Re-validate on each container start.

**Warning signs:**
- Fan speed changes succeed but actual fan RPM stays the same
- Same code works on some reboots and fails on others
- `ls /sys/class/hwmon/hwmon*/name` shows a different chip name at the configured index

**Phase to address:**
Hardware path detection utility (initial setup phase). The detection script must enumerate by name, not by index, and write the resolved absolute path to the `.env` file.

---

### Pitfall 2: pwm1_enable Does Not Exist on QNAP Embedded Controller Chips

**What goes wrong:**
Code attempts to write `1` to `pwm1_enable` to switch the fan into manual mode before writing a PWM value. On QNAP hardware using the IT8528/ITE embedded controller or the `qnap-mcu-hwmon` driver, `pwm1_enable` is an optional sysfs attribute that the driver deliberately does not create because the EC chip does not support a mode-switch — PWM is always enabled. The write fails with `No such file or directory` or `Permission denied`, and the app crashes or logs a hard error.

**Why it happens:**
The hwmon sysfs specification defines `pwmX_enable` as optional. Generic fan control documentation and many tutorials assume it exists and instruct readers to write `1` to it before writing the PWM value. Developers copy these patterns without checking whether their specific driver implements the attribute.

The QNAP TS-469L uses the ITE IT8721F SuperIO chip (IT87 family). The `it87` kernel module typically does expose `pwm1_enable`. However, if the `qnap-mcu-hwmon` or `qnap-ec` driver path is used instead, `pwm1_enable` may not be present.

**How to avoid:**
Always check for the existence of `pwmX_enable` before reading or writing it. Use `os.path.exists()` (Python) before any read or write. If the attribute is absent, assume PWM is always enabled and proceed directly to writing the `pwmX` value. Log a warning that mode-switching is not available on this chip.

```python
enable_path = "/sys/class/hwmon/hwmon2/pwm1_enable"
if os.path.exists(enable_path):
    with open(enable_path, "w") as f:
        f.write("1")
else:
    logger.warning("pwm1_enable not found — PWM always enabled on this chip")
```

**Warning signs:**
- `FileNotFoundError` or `PermissionError` on `pwm1_enable` at startup
- `sensors-detect` or `sensors` output shows `pwm1` but no `pwm1_enable`
- QNAP-EC / qnap-mcu-hwmon driver in use (check `cat /sys/class/hwmon/hwmonN/name`)

**Phase to address:**
Backend API implementation phase. The PWM write function must include an existence check before touching `pwm1_enable`.

---

### Pitfall 3: sysfs Writes Fail with Read-Only Filesystem After TrueNAS SCALE 23.10+

**What goes wrong:**
Everything works fine. TrueNAS is updated to Cobia (23.10) or later (Dragonfish 24.04, Electric Eel 24.10). Suddenly every attempt to write to `/sys/class/hwmon/hwmonX/pwm1` or `pwm1_enable` produces `OSError: [Errno 30] Read-only file system`. The container is still running as privileged. Nothing else changed.

**Why it happens:**
TrueNAS SCALE 23.10 introduced additional kernel-level sysfs namespace isolation for containers. The privileged flag alone is insufficient in some configurations because the container's sysfs mount may be a read-only namespace projection rather than the real host sysfs.

**How to avoid:**
In TrueNAS SCALE Electric Eel (Docker-based apps), enable the "Host Network Namespace" option (previously labeled "Provide access to node network namespace") for the container in the TrueNAS UI. This grants access to the host's actual sysfs mount where writes are permitted. Document this as a required deployment step. Add a startup health check that writes a test value and reports clearly if sysfs access is read-only.

**Warning signs:**
- `OSError: [Errno 30] Read-only file system` on any sysfs write
- `docker inspect` shows `/sys` mounted with `ro` flag inside the container
- The app worked before a TrueNAS upgrade and broke immediately after

**Phase to address:**
Deployment / Docker configuration phase. The docker-compose.yml and deployment documentation must include the host network namespace requirement as an explicit checklist item.

---

### Pitfall 4: Fan Left in Manual Mode When Container Crashes or Is Killed with SIGKILL

**What goes wrong:**
The container sets `pwm1_enable` to `1` (manual mode) and takes control of the fan at startup. The container is then killed with `docker kill`, OOM-killed by the kernel, or crashes with an unhandled exception. The cleanup code that was supposed to write `2` back to `pwm1_enable` (restoring automatic control) never runs. The fan is now stuck in manual mode at whatever PWM value was last set — potentially dangerously low — until the next reboot or manual intervention.

**Why it happens:**
SIGKILL cannot be caught, blocked, or ignored by any process. The Python app can register a SIGTERM handler to run cleanup, but Docker always escalates to SIGKILL after its grace period (default 10 seconds). If cleanup takes longer than 10 seconds, or if the container is hard-killed, cleanup is skipped. Additionally, if the Python process is not PID 1 inside the container (e.g., it is launched via a shell script), Docker sends SIGTERM to the shell (PID 1) which does not forward it to Python, so cleanup code is never invoked even for SIGTERM.

**How to avoid:**
1. Register SIGTERM and SIGINT handlers explicitly in Python to write `2` to `pwm1_enable` before exiting.
2. Use the exec form of `CMD`/`ENTRYPOINT` in the Dockerfile (`["python", "app.py"]`, not `python app.py`) so Python is PID 1 and receives signals directly.
3. Alternatively, use `--init` in `docker run` or add `init: true` in docker-compose to use `tini` as PID 1, which properly forwards signals.
4. Set `stop_grace_period` in docker-compose to allow enough time for cleanup (e.g., `stop_grace_period: 30s`).
5. Keep cleanup code fast: just two sysfs writes. No HTTP calls, no file I/O beyond `/sys`.
6. Accept that SIGKILL is unrecoverable; the minimum PWM floor (PWM 30) limits the damage if cleanup is skipped.

```python
import signal, sys

def restore_auto_fan():
    with open("/sys/class/hwmon/hwmon2/pwm1_enable", "w") as f:
        f.write("2")

signal.signal(signal.SIGTERM, lambda *_: (restore_auto_fan(), sys.exit(0)))
signal.signal(signal.SIGINT,  lambda *_: (restore_auto_fan(), sys.exit(0)))
```

**Warning signs:**
- `docker stop` takes the full grace period before the container exits (means SIGTERM is not being handled)
- Container exits with code 137 (= killed by SIGKILL, cleanup was skipped)
- After a container restart, the fan is at an unexpected speed with no automatic adjustment

**Phase to address:**
Backend API implementation phase. Signal handling must be implemented alongside the initial PWM write functionality, not added as an afterthought.

---

### Pitfall 5: Blocking sysfs File I/O Inside an async def FastAPI Endpoint Freezes the Event Loop

**What goes wrong:**
A FastAPI endpoint reads `/sys/class/hwmon/hwmonX/fan1_input` using a plain `open()` call inside an `async def` function. The sysfs read occasionally blocks for tens of milliseconds when the kernel driver is busy (e.g., I2C/SMBus bus is contended). During that block, the entire asyncio event loop is frozen — no other requests are served, no polling responses go out, the UI appears hung.

**Why it happens:**
`async def` endpoints in FastAPI run on the asyncio event loop. Any synchronous blocking call inside them — including plain file I/O — blocks the single event loop thread. Developers assume file reads are instant; sysfs reads from hardware chips over slow buses (I2C, LPC) are not. A normal `open()` / `read()` is a synchronous blocking call regardless of the file type.

**How to avoid:**
Wrap all sysfs reads and writes in `asyncio.to_thread()` (Python 3.9+) to offload them to a thread pool without blocking the event loop:

```python
import asyncio

async def read_pwm() -> int:
    def _read():
        with open("/sys/class/hwmon/hwmon2/pwm1") as f:
            return int(f.read().strip())
    return await asyncio.to_thread(_read)
```

Alternatively, define the hardware I/O functions as plain `def` (not `async def`) and let FastAPI automatically offload them to its thread pool — but this only works for endpoint handler functions, not helper calls inside an `async def`.

Do not use `threading.Lock` inside async code; use `asyncio.Lock` instead to prevent concurrent writes to the same PWM path.

**Warning signs:**
- Dashboard freezes or hangs intermittently for 200-500ms
- All poll requests queue up and resolve simultaneously after a delay
- Python `asyncio` debug mode logs "Executing... took 0.XXX seconds" warnings

**Phase to address:**
Backend API implementation phase. Architecture decision should be made upfront: either use all `def` endpoints with FastAPI's thread pool, or use `async def` + `asyncio.to_thread` consistently.

---

### Pitfall 6: Kernel Module for it87 Chip Wiped on Every TrueNAS SCALE Upgrade

**What goes wrong:**
The QNAP TS-469L uses the ITE IT8721F (IT87 family) SuperIO chip. The `it87` kernel module is not built into the TrueNAS SCALE kernel by default. A user compiles and installs it manually. Fan control works. TrueNAS is updated. The update overwrites the kernel, the module is gone, and the app can no longer read or write hwmon data. This repeats on every update.

**Why it happens:**
TrueNAS SCALE is a locked-down appliance OS. Since Cobia (23.10), custom kernel module compilation requires enabling developer mode (`install-dev-tools`), which iXsystems explicitly states disqualifies your system from receiving support. Kernel modules compiled against one kernel version are not compatible with a different kernel version and must be recompiled after each OS update.

Additionally, the approach confirmed working on Dragonfish (24.04) does not work on Electric Eel (24.10-RC) according to community reports.

**How to avoid:**
1. At the outset, verify which hwmon chip is exposed on the TS-469L's running kernel without a custom module. Check `ls /sys/class/hwmon/*/name` immediately — TrueNAS SCALE may already load a compatible driver.
2. If the `it87` module must be loaded manually, document the `modprobe it87` requirement as a host-level prerequisite (done outside Docker, in a TrueNAS init script).
3. Consider using a TrueNAS init script to run `modprobe it87` at boot, checking current kernel compatibility after each update.
4. Treat the kernel module as an external dependency — if it disappears after an OS update, the app should fail gracefully and report a clear error (`hwmon path not found — check that it87 module is loaded`) rather than crashing silently.
5. Include a startup health check endpoint that reports whether all configured sysfs paths are accessible.

**Warning signs:**
- After a TrueNAS update, `/sys/class/hwmon/*/name` no longer shows `it87` or equivalent
- The detection utility reports no usable hwmon paths
- `modinfo it87` fails or `modprobe it87` errors

**Phase to address:**
Hardware path detection utility phase and deployment documentation phase. The detection script must test for the module's presence and fail with a human-readable message.

---

### Pitfall 7: Fan Completely Stopped by Setting PWM 0 — Hardware Damage Risk

**What goes wrong:**
A user drags the PWM slider to 0 (or an API call sends `pwm=0`) believing this means "minimum speed." On many fan controllers, PWM 0 stops the fan entirely. In a NAS enclosure with no redundant airflow, the CPU or disks may overheat within minutes. On some motherboard controllers, stopping the fan triggers a hardware-level "fan failure" alert that shuts the system down.

**Why it happens:**
The mapping from PWM 0-255 to fan behavior is hardware-specific and non-linear. PWM 0 does not universally mean "minimum safe speed" — it means "no drive signal," which on most fans means the fan stops. Developers expose the full 0-255 range in the UI without a floor guard.

**How to avoid:**
Enforce a server-side minimum PWM floor (the project already specifies `PWM_FLOOR = 30`). Clamp all incoming PWM values: `pwm = max(PWM_FLOOR, min(255, requested_pwm))`. Never expose the raw 0 value in the UI — the slider minimum should be `PWM_FLOOR`. Validate on both the frontend (slider minimum) and the backend (server-side clamp). Show a warning in the UI when the slider is below PWM 40 (as already planned).

**Warning signs:**
- API accepts `pwm=0` and writes it without clamping
- Fan RPM drops to 0 and stays there (read from `fan1_input`)
- System thermal events or emergency shutdown after manual fan control

**Phase to address:**
Backend API implementation phase (input validation and clamping) and frontend phase (slider minimum + warning display).

---

## Technical Debt Patterns

| Shortcut | Immediate Benefit | Long-term Cost | When Acceptable |
|----------|-------------------|----------------|-----------------|
| Hardcode `/sys/class/hwmon/hwmon2/pwm1` during dev | No detection logic to write | Breaks on reboot; must re-detect manually every time | Never — use env var with detection utility |
| Skip `pwm1_enable` existence check | Simpler code | Crashes on QNAP MCU drivers that omit the attribute | Never — one `os.path.exists()` call costs nothing |
| Use shell form `CMD python app.py` in Dockerfile | Slightly shorter Dockerfile | SIGTERM never reaches Python; fan stuck in manual mode on shutdown | Never for hardware-controlling apps |
| Poll sysfs at 500ms interval in every tab | More "real-time" feel | Multiple open tabs hammer sensors; SMBus contention | Never — control poll rate server-side |
| Catch all exceptions silently and return stale data | App never crashes | Errors are invisible; hardware failures go unnoticed | Never — log errors explicitly |
| Skip graceful shutdown cleanup for MVP | Faster initial delivery | Fan stuck at last manual PWM after any container restart | Never — two sysfs writes take milliseconds |

---

## Integration Gotchas

| Integration | Common Mistake | Correct Approach |
|-------------|----------------|------------------|
| Linux sysfs hwmon | Assuming `hwmonN` index is stable | Enumerate by chip name at startup; store resolved absolute path |
| Linux sysfs hwmon | Writing `pwm1_enable` without checking existence | `os.path.exists()` check first; log warning if absent |
| Docker + TrueNAS SCALE 23.10+ | Assuming `privileged: true` is sufficient for sysfs writes | Also enable host network namespace in TrueNAS app settings |
| Docker signal handling | Using shell form `CMD` / `ENTRYPOINT` | Use exec form `["python", "app.py"]` so Python is PID 1 |
| FastAPI async endpoints | Calling `open(sysfs_path)` directly in `async def` | Wrap in `asyncio.to_thread()` or use `def` endpoint |
| it87 kernel module | Loading module inside Docker container | Load on host via TrueNAS init script; container reads already-exposed sysfs |
| TrueNAS SCALE OS updates | Treating kernel module as permanent | Detect module absence at startup; document re-load procedure |

---

## Performance Traps

| Trap | Symptoms | Prevention | When It Breaks |
|------|----------|------------|----------------|
| Each browser tab independently polls the API | SMBus/LPC bus contention; occasional read errors; higher CPU wake-up rate | Server-side push (SSE or single server-polling loop) regardless of tab count | 2+ open tabs at aggressive interval |
| Reading all sysfs values on every API request without caching | Each `/stats` call does 3-4 file opens; latency spikes under slow bus | Cache sensor reads for 1 second; serve cache to all concurrent requests | Under any load — sysfs reads are not free |
| Debounce on client only, not server | Rapid slider movement sends many writes if debounce is bypassed (e.g., direct API call) | Enforce rate limiting or a per-path write cooldown on the server | API used directly without UI |
| Logging every fan speed change to stdout without rotation | Log fills container disk if container is long-running | Use Python's `logging` with `RotatingFileHandler` or keep logs minimal | Months of continuous operation |

---

## Security Mistakes

| Mistake | Risk | Prevention |
|---------|------|------------|
| Running the full app as root inside the container | If the app is compromised, attacker has root on the host (privileged container = host root) | Run app as non-root user inside the container; only the sysfs-write helper needs root |
| Exposing port 8080 on all interfaces without noting the homelab trust assumption | Dashboard reachable from any network interface the host has | Bind to `127.0.0.1` or the LAN interface only via Docker port binding; document this explicitly |
| No input validation on the PWM endpoint | Caller sends `pwm=-1` or `pwm=999` or a non-integer | Server-side validation: reject non-integers, clamp to [PWM_FLOOR, 255] |
| No rate limiting on the PWM write endpoint | Automated caller can write PWM thousands of times per second, stressing hardware | Apply a per-endpoint rate limit (e.g., 10 writes/sec max) |

---

## UX Pitfalls

| Pitfall | User Impact | Better Approach |
|---------|-------------|-----------------|
| No feedback when PWM write fails | User moves slider, nothing happens, no indication of failure | Show error toast / status message on API error response |
| Slider jumps back to server value on every poll cycle while user is dragging | Slider is impossible to move smoothly | Suppress poll updates to the slider while user is actively dragging; only sync on mouseup |
| Displaying raw PWM 0-255 without any "% of max" translation | User has no intuition for what PWM 80 means | Show both raw PWM and approximate percentage; label the floor |
| No visual distinction between "readings are stale" and "readings are live" | User sees old data and trusts it | Show last-updated timestamp; fade or flag values when poll fails |
| Low fan speed warning appears immediately at slider minimum | Alarm fatigue — warning visible as soon as user touches the slider | Only show warning after slider is released and PWM is confirmed applied below threshold |

---

## "Looks Done But Isn't" Checklist

- [ ] **PWM write endpoint:** Verify server-side clamping is applied — test with `curl -X POST /fan/pwm -d '{"pwm": 0}'` and confirm response returns `PWM_FLOOR`, not 0
- [ ] **Shutdown cleanup:** Verify `docker stop` triggers fan restoration — check that `pwm1_enable` is `2` after container stops, fan RPM rises
- [ ] **hwmon path stability:** Reboot the NAS and confirm the container still writes to the correct PWM path — not a stale index
- [ ] **pwm1_enable existence:** Start the container with a driver that lacks `pwm1_enable` and confirm no crash, only a logged warning
- [ ] **Signal handling PID 1:** Confirm Python is PID 1 inside the container (`docker exec <id> cat /proc/1/cmdline`); not a shell
- [ ] **sysfs read-only check:** On first start, attempt a test write and report clearly if sysfs is read-only (TrueNAS namespace issue)
- [ ] **Kernel module at startup:** If `it87` is required, verify the detection utility reports a clear error if the module is not loaded — not a silent empty path
- [ ] **Slider vs. server sync:** Open two browser tabs, change fan speed in one, confirm the other tab updates within the poll interval without slider fighting

---

## Recovery Strategies

| Pitfall | Recovery Cost | Recovery Steps |
|---------|---------------|----------------|
| Fan stuck in manual mode after SIGKILL | LOW | `echo 2 > /sys/class/hwmon/hwmonX/pwm1_enable` on host, or reboot |
| Wrong hwmon path after reboot | LOW | Re-run detection utility, update `.env`, restart container |
| sysfs read-only after TrueNAS update | MEDIUM | Enable host network namespace in TrueNAS app settings; no code changes needed |
| it87 module wiped by TrueNAS update | MEDIUM | Re-run `modprobe it87` on host (or add to init script), verify hwmon paths, restart container |
| Broken signal handling (shell PID 1) | LOW | Fix Dockerfile `CMD` to exec form; rebuild image |
| PWM 0 sent to hardware, fan stopped | LOW | Write a safe PWM value manually (`echo 128 > /sys/class/hwmon/hwmonX/pwm1`) from host shell |

---

## Pitfall-to-Phase Mapping

| Pitfall | Prevention Phase | Verification |
|---------|------------------|--------------|
| Hardcoded hwmon index | Phase: Hardware detection utility | Reboot, confirm container still works without `.env` changes |
| Missing `pwm1_enable` | Phase: Backend API — PWM write function | Test with `pwm1_enable` file removed; no crash, only warning log |
| sysfs read-only (TrueNAS 23.10+) | Phase: Docker / deployment config | Write test at startup; deployment doc includes namespace checkbox |
| Fan stuck in manual mode on SIGKILL | Phase: Backend API — signal handling | `docker stop` then check `pwm1_enable` value on host |
| Blocking sysfs I/O in async endpoint | Phase: Backend API — async architecture decision | Load test with concurrent requests; measure event loop block time |
| Kernel module wiped by OS update | Phase: Hardware detection utility + deployment docs | Simulate by unloading module; confirm startup error is human-readable |
| Fan stopped at PWM 0 | Phase: Backend API (input validation) + Frontend (slider min) | Send `pwm=0` via API; confirm floor is enforced |
| Slider fight with poll cycle | Phase: Frontend — UX implementation | Drag slider while actively polling; confirm no jump-back |

---

## Sources

- [Linux kernel hwmon/sysfs-interface documentation](https://docs.kernel.org/hwmon/sysfs-interface.html)
- [Linux sysfs rules — Rules on how to access information in sysfs](https://docs.kernel.org/admin-guide/sysfs-rules.html)
- [QNAP MCU hwmon kernel driver documentation](https://www.kernel.org/doc/html/latest/hwmon/qnap-mcu-hwmon.html)
- [Arch Linux Wiki — Fan speed control](https://wiki.archlinux.org/title/Fan_speed_control)
- [Stable device path for Linux hwmon interfaces — joonas.fi (2021)](https://joonas.fi/2021/07/stable-device-path-for-linux-hwmon-interfaces/)
- [TrueNAS Community — Docker container fan control from HDD temp](https://forums.truenas.com/t/how-i-used-a-docker-container-to-adjust-the-fans-from-the-hdd-temp/11146)
- [TrueNAS Community — Adventures in TrueNAS SCALE on QNAP hardware](https://www.truenas.com/community/threads/adventures-in-truenas-scale-on-qnap-hardware.95372/page-2)
- [Unraid bug report — Auto Fan Control assumes pwmX_enable exists](https://forums.unraid.net/bug-reports/stable-releases/692-auto-fan-control-assumes-pwm-enable-sysfs-attribute-exists-r1617/)
- [GitHub — asustor-trueNAS-fancontrol (it87 kmod persistence pattern)](https://github.com/truehaley/asustor-trueNAS-fancontrol)
- [GitHub — QNAP-EC kernel module](https://github.com/Stonyx/QNAP-EC)
- [GitHub — guedou/TS-453Be fan control documentation](https://github.com/guedou/TS-453Be/blob/master/doc/fan_control.md)
- [Docker signal handling — PID 1 problem](https://petermalmgren.com/signal-handling-docker/)
- [Why your Dockerized application isn't receiving signals — Hynek Schlawack](https://hynek.me/articles/docker-signals/)
- [FastAPI race conditions and global variables — DataSci Ocean](https://datasciocean.com/en/other/fastapi-race-condition/)
- [Arch Linux Forums — pwmconfig pwm1_enable stuck to 2](https://bbs.archlinux.org/viewtopic.php?id=122412)
- [Raspberry Pi Forums — Kernel 6.5.5 PWM fan control via hwmon no longer working](https://forums.raspberrypi.com/viewtopic.php?t=356881)

---
*Pitfalls research for: NAS fan controller web dashboard (QNAP TS-469L / TrueNAS SCALE / Docker / hwmon sysfs)*
*Researched: 2026-03-03*
