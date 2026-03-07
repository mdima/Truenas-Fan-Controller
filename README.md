# TrueNAS Fan Controller

A Blazor Server web app that reads temperature and fan speed from a TrueNAS host over SSH and lets you control fan PWM from any browser on your LAN.
This project was made entirely through vibe coding with [Claude](https://claude.ai) — no manual code was written. It was created for studying purposes, to explore how far AI-assisted development can go in producing a complete, working application with tests, documentation, and deployment configuration.

![Dashboard Screenshot](screenshot.png)

---

## Quick Start

### 1. Prerequisites

- Docker Engine 20.10+ with the Compose v2 plugin (`docker compose version` should return v2.x)
- SSH access to your TrueNAS host (root or a user with sysfs read/write access)
- Git (to clone this repo)

### 2. Set up SSH key authentication

Generate a dedicated ed25519 key pair (no passphrase — the container cannot prompt for one):

```bash
ssh-keygen -t ed25519 -f ~/.ssh/truenas_key -N ""
```

Copy the public key to your TrueNAS host:

```bash
ssh-copy-id -i ~/.ssh/truenas_key.pub root@truenas.local
```

Verify the key works:

```bash
ssh -i ~/.ssh/truenas_key root@truenas.local "echo connected"
```

### 3. Detect hardware paths

Copy the example environment file and set your SSH credentials:

```bash
cp .env.example .env
```

Edit `.env` and update `SSH__Host` and `SSH__Username` to match your TrueNAS host. Then run the detection utility:

```bash
docker compose run --rm nasfancontroller --detect
```

The utility connects to TrueNAS over SSH, scans hwmon chips, and prints the sysfs paths for temperature, fan RPM, and PWM control.

### 4. Configure .env

Copy the detected paths into your `.env` file:

```
Hardware__TempInputPath=/sys/class/thermal/thermal_zone0/temp
Hardware__FanInputPath=/sys/class/hwmon/hwmon2/fan1_input
Hardware__PwmPath=/sys/class/hwmon/hwmon2/pwm1
Hardware__PwmEnablePath=/sys/class/hwmon/hwmon2/pwm1_enable
```

Use the exact paths the detection utility printed — hwmon numbering is system-specific.

### 5. Run

Build and start the container:

```bash
docker compose up -d
```

Open the dashboard in your browser: `http://<host-ip>:8080`

You should see live temperature, fan RPM, CPU usage, and a PWM slider.

---

## SSH Setup on TrueNAS

### Enable the SSH service

Log in to the TrueNAS web UI and navigate to the SSH service settings. The exact menu path varies by TrueNAS version — refer to the [TrueNAS documentation](https://www.truenas.com/docs/) for your release. Enable the SSH service and set it to start automatically.

### Generate an ed25519 key pair

Run this on the machine that will host the Docker container (not on TrueNAS):

```bash
ssh-keygen -t ed25519 -f ~/.ssh/truenas_key -N ""
```

This creates `~/.ssh/truenas_key` (private key) and `~/.ssh/truenas_key.pub` (public key).

### Copy the public key to TrueNAS

```bash
ssh-copy-id -i ~/.ssh/truenas_key.pub root@<truenas-ip>
```

If `ssh-copy-id` is not available on your system, append the public key manually:

```bash
cat ~/.ssh/truenas_key.pub | ssh root@<truenas-ip> "mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys"
```

### Verify the connection

```bash
ssh -i ~/.ssh/truenas_key root@<truenas-ip> "cat /sys/class/hwmon/hwmon0/name"
```

If this prints a chip name (e.g., `it8720` or `nct6775`), the key is working correctly.

### Key file permissions

The private key must be readable by the user running Docker. The compose file mounts it read-only at `/app/ssh/key` inside the container — the `SSH__KeyPath` variable must stay at that value.

---

## Configuration Reference

All configuration is done through environment variables in `.env`. Copy `.env.example` to `.env` as your starting point.

| Variable | Required | Description | Default |
|---|---|---|---|
| `SSH__Host` | Yes | Hostname or IP of TrueNAS machine | `truenas.local` |
| `SSH__Port` | No | SSH port | `22` |
| `SSH__Username` | Yes | SSH user with sysfs access | `root` |
| `SSH__KeyPath` | No | Private key path inside container — do not change | `/app/ssh/key` |
| `Hardware__TempInputPath` | Yes | sysfs path to temperature sensor (millidegrees Celsius) | — |
| `Hardware__FanInputPath` | Yes | sysfs path to fan RPM input | — |
| `Hardware__PwmPath` | Yes | sysfs path to PWM control output (0-255) | — |
| `Hardware__PwmEnablePath` | No | sysfs path to PWM mode control (1=manual, 2=auto) | — |

`Hardware__PwmEnablePath` is optional. If omitted or the path does not exist on the remote host, the app logs a warning and continues. Fan speed control via the PWM path still works — only the mode-switching step is skipped.

---

## Hardware Detection

The `--detect` flag connects to TrueNAS over SSH and scans for hwmon chips:

```bash
docker compose run --rm nasfancontroller --detect
```

**What it does:**

1. Connects using the SSH credentials from `.env`
2. Lists all hwmon chips found under `/sys/class/hwmon/`
3. For each chip, reads the chip name and available inputs (temp, fan, pwm)
4. Prints recommended paths for your `.env`

**Sample output:**

```
Detected hwmon chips on truenas.local:
  hwmon0: acpitz
  hwmon1: coretemp
  hwmon2: it8720 (IT8720F Super IO)
    temp1_input  = /sys/class/hwmon/hwmon2/temp1_input  (36000 millidegrees)
    fan1_input   = /sys/class/hwmon/hwmon2/fan1_input   (1200 RPM)
    pwm1         = /sys/class/hwmon/hwmon2/pwm1         (current: 180)
    pwm1_enable  = /sys/class/hwmon/hwmon2/pwm1_enable  (current: 2)

Suggested .env additions:
  Hardware__TempInputPath=/sys/class/hwmon/hwmon2/temp1_input
  Hardware__FanInputPath=/sys/class/hwmon/hwmon2/fan1_input
  Hardware__PwmPath=/sys/class/hwmon/hwmon2/pwm1
  Hardware__PwmEnablePath=/sys/class/hwmon/hwmon2/pwm1_enable
```

Re-run `--detect` after a TrueNAS reboot — hwmon numbering can change between reboots.

---

## Running

### Start

```bash
docker compose up -d
```

The container builds the image on first run. Subsequent starts use the cached image. The container restarts automatically after host reboots (`restart: unless-stopped`).

### View logs

```bash
docker compose logs -f nasfancontroller
```

### Stop

```bash
docker compose down
```

On shutdown, the app sends a final SSH command to restore automatic fan mode on the TrueNAS host. The compose file includes `stop_grace_period: 30s` to give this enough time to complete. If SSH is unreachable at shutdown, the fan stays in manual mode until TrueNAS reboots.

---

## Troubleshooting

### SSH connection refused

**Symptoms:** Container exits immediately, logs show `Connection refused` or `No route to host`

**Fix:**
1. Verify the SSH service is running on TrueNAS (check the TrueNAS web UI)
2. Confirm `SSH__Host` in `.env` is the correct IP or hostname
3. Confirm `SSH__Port` matches the TrueNAS SSH port (default 22)
4. Check that your firewall or router is not blocking port 22 to the TrueNAS machine

Test manually: `ssh -i ~/.ssh/truenas_key root@<truenas-ip>`

### SSH permission denied

**Symptoms:** Logs show `Permission denied (publickey)` or `Authentication failed`

**Fix:**
1. Verify the public key was copied to TrueNAS: `ssh-copy-id -i ~/.ssh/truenas_key.pub root@<truenas-ip>`
2. Confirm `SSH__Username` in `.env` matches the user you copied the key to
3. Check the private key file exists at the path in `compose.yaml` volumes section
4. On Linux/macOS: verify the key file permissions are `600`: `chmod 600 ~/.ssh/truenas_key`

### Wrong hwmon paths

**Symptoms:** Logs show `path not found` or `no such file or directory` for a hardware path

**Cause:** hwmon chip numbering (hwmon0, hwmon1, ...) is assigned by the kernel at boot and can change after a TrueNAS reboot or kernel/driver update.

**Fix:** Re-run detection and update `.env` with the new paths:

```bash
docker compose run --rm nasfancontroller --detect
```

### Port conflict

**Symptoms:** `docker compose up` fails with `address already in use` on port 8080

**Fix:** Edit `compose.yaml` and change the left side of the port mapping:

```yaml
ports:
  - 9090:8080   # change 9090 to any available port
```

Then access the dashboard at `http://<host-ip>:9090`.

### Container restarts in a loop

**Symptoms:** `docker compose ps` shows the container restarting repeatedly

**Fix:**
1. Check logs: `docker compose logs nasfancontroller`
2. The startup validator prints specific error messages for each failure mode
3. Common causes: SSH credentials wrong, SSH service not running, hardware paths not set in `.env`
4. Fix the identified issue, then restart: `docker compose up -d`

### Windows host SSH key path

**Symptoms:** Container can't find the SSH key; logs show key file missing

**Cause:** The `~` shorthand in volume paths may not expand correctly on Windows Docker Desktop.

**Fix:** Use an absolute path in `compose.yaml`:

```yaml
volumes:
  - C:/Users/yourusername/.ssh/truenas_key:/app/ssh/key:ro
```

---

## How It Works

The app is a Blazor Server application running in a Docker container on any machine on your LAN. It connects to your TrueNAS host over SSH using a pre-configured key pair, then reads temperature and fan speed from the TrueNAS sysfs interface every 3 seconds. Readings are pushed to the browser in real time via SignalR (the standard Blazor Server transport). When you move the fan speed slider, the app writes a PWM value to the TrueNAS sysfs fan control path over SSH. On shutdown (SIGTERM), it sends a final SSH command to restore automatic fan mode on TrueNAS so the fans continue operating normally if the controller stops running.

---

## Development

Run locally without Docker (requires .NET 10 SDK):

```bash
# Set SSH and hardware env vars, then:
dotnet run --project src/NasFanController
```

Run the unit test suite:

```bash
dotnet test
```

119 unit tests cover SSH connection management, monitoring service, fan control, Blazor components, and the --detect hardware scanner.
