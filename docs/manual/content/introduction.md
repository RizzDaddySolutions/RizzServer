# About this manual

This manual explains how to install, configure, verify and maintain RizzServer {{version}} on every platform it
supports. It is written for system integrators and for the IT and OT administrators who look after the computers it
runs on. What each driver does, how tags are addressed and how to build a project are covered in the
[README](../../../README.md).

## What you will install

RizzServer is an OPC UA server that collects data from other protocols (Modbus TCP and RTU, RS-232, MQTT, OPC DA and
OPC UA) and serves it as OPC UA nodes. It comes as two programs that share the same runtime and the same project file:

| Program | What it is | Typical use |
|---|---|---|
| **RizzServer** (desktop app) | The Avalonia user interface with the runtime built in: project tree, editors, tag grid, Quick Client, Protocol Designer | Engineering workstations; small systems where the app itself serves OPC UA |
| **rizzserver-service** (headless service) | The same runtime with no user interface, plus a REST API for configuration and monitoring | Servers, industrial PCs, Raspberry Pi, containers: anything that must run unattended and start on boot |

The two work together: the desktop app can open the project of a headless service across the network
(**File ▸ Connect to Service…**), edit it, and start or stop its runtime. The service keeps running when the app is
closed. See [Connecting the desktop app to a headless service](connecting-the-desktop-app.md).

> [!NOTE]
> Both programs are published **self-contained**: the .NET 10 runtime is inside the package, so nothing else needs
> to be installed on the target computer apart from a few operating-system libraries on Linux.

## Deliveries

| Package | Contents | For |
|---|---|---|
| `RizzServer-<version>-x64.msi` | Desktop app, Start menu shortcut, in-place upgrades | Windows 10, 11, Windows Server 2016 or newer |
| `RizzServer-<version>-<rid>.zip` / `.tar.gz` | Desktop app, portable (extract and run) | Windows, Linux, macOS |
| `RizzServer.Service-<version>-<rid>.zip` / `.tar.gz` | Headless service, portable | Windows, Linux, macOS (installed as a service with the steps in this manual) |
| `Dockerfile`, `deploy/docker-compose.yml` | Headless service as a container image | Any Docker or Podman host |

`<rid>` is the .NET runtime identifier of the target: `win-x64`, `linux-x64`, `linux-arm64`, `osx-x64` (Intel) or
`osx-arm64` (Apple silicon). How to produce the packages is in [Building the packages](building-packages.md).

## The installation at a glance

| Step | What you do | Where in this manual |
|---|---|---|
| 1. Plan | Check the platform, the hardware and the network ports | [System requirements](requirements.md) |
| 2. Build | Produce the packages for your platforms (once per version) | [Building the packages](building-packages.md) |
| 3. Install | Install the desktop app, the service, or both | [Windows](windows.md), [Linux](linux.md), [macOS](macos.md), [Docker](docker.md) |
| 4. Configure | Set where the API listens, create API keys, turn on HTTPS | [Configuring the headless service](service-configuration.md) |
| 5. Connect | Open the service's project from the desktop app; the API key is entered once and saved securely | [Connecting the desktop app](connecting-the-desktop-app.md) |
| 6. Verify | Check the service, the API and the OPC UA endpoint | [Verifying the installation](verifying.md) |
| 7. Maintain | Back up, upgrade, remove | [Upgrades, backups and removal](maintenance.md) |

## Which setup do I need?

- **One engineering PC that also serves OPC UA.** Install the desktop app only. The runtime runs inside the app
  while it is open.
- **An unattended gateway.** Install the headless service on the gateway computer (as a Windows service, a systemd
  service, a launchd daemon or a container) and the desktop app on the engineer's computer to configure it.
- **A redundant pair.** Two headless services, configured as described under *Redundancy* in the README.

> [!WARNING]
> Do not run the desktop app's runtime and the service on the same computer at the same time with the same
> project: both would try to open the same OPC UA port (4840 by default).
