# System requirements

RizzServer runs wherever .NET 10 runs. The lists below are the operating systems that .NET 10 supports and that the
RizzServer packages are built for.

## Operating systems

| Platform | Versions | Architectures | Package |
|---|---|---|---|
| Windows | 10 (21H2 or newer), 11 | x64 | MSI or `win-x64` archive |
| Windows Server | 2016, 2019, 2022, 2025 (Desktop Experience or Server Core for the service) | x64 | MSI or `win-x64` archive |
| Ubuntu | 22.04 LTS, 24.04 LTS and newer | x64, Arm64 | `linux-x64`, `linux-arm64` |
| Debian | 12, 13 | x64, Arm64 | `linux-x64`, `linux-arm64` |
| Raspberry Pi OS | 64-bit (Bookworm or newer) on a Pi 4 or Pi 5 | Arm64 | `linux-arm64` |
| Red Hat Enterprise Linux, Rocky, AlmaLinux | 8, 9, 10 | x64, Arm64 | `linux-x64`, `linux-arm64` |
| Fedora | 42 and newer | x64, Arm64 | `linux-x64`, `linux-arm64` |
| SUSE Linux Enterprise, openSUSE Leap | 15.7, 16.0 | x64, Arm64 | `linux-x64`, `linux-arm64` |
| macOS | 14 Sonoma, 15 Sequoia, 26 Tahoe | Apple silicon, Intel | `osx-arm64`, `osx-x64` |
| Docker | Any host that runs Linux containers (Docker Engine, Docker Desktop, Podman) | x64, Arm64 | `Dockerfile` |

> [!NOTE]
> The desktop app needs a graphical desktop (Windows, macOS, or X11/XWayland on Linux). Servers without a
> desktop run the headless service and are configured from the desktop app on another computer, or through the REST
> API.

Linux packages need **glibc 2.27 or newer** (every distribution listed above has it). Alpine Linux and other musl
distributions are not covered by the published archives; use the Docker image instead.

## Feature support by platform

| Feature | Windows | Linux | macOS | Docker |
|---|---|---|---|---|
| Desktop app | Yes | Yes (X11/XWayland) | Yes | No |
| Headless service | Windows service | systemd | launchd | Yes |
| Modbus TCP, MQTT, OPC UA client | Yes | Yes | Yes | Yes |
| Serial drivers (Modbus RTU, RS-232) | `COM3` | `/dev/ttyUSB0` | `/dev/tty.usbserial-…` | Mapped devices |
| OPC DA (classic) | Yes, with the OPC Core Components (x86 build) | No | No | No |
| API key saved by the desktop app | Credential Manager | Secret Service keyring | Keychain | n/a |

## Hardware

RizzServer is light. The figures below are planning guidance for the service, not measured limits; the desktop app adds about 150 MB of memory for its user
interface.

| Size of the project | CPU | Memory | Disk |
|---|---|---|---|
| Up to 1,000 tags | 1 core (Raspberry Pi 4 or better) | 512 MB free | 300 MB |
| Up to 10,000 tags | 2 cores | 1 GB free | 500 MB |
| More, or many fast scan rates | 4 cores | 2 GB free | 1 GB |

Disk use grows only with the event log and the audit log in the data folder.

## Network ports

| Port | Protocol | Direction | Used for | Default exposure |
|---|---|---|---|---|
| 4840/tcp | OPC UA (`opc.tcp`) | Inbound | OPC UA clients (SCADA, historians, MES) | All interfaces |
| 4840/tcp (or the server's port) | OPC UA (`opc.tcp`) | Outbound | OPC UA servers read by OPC UA client channels | n/a |
| 5080/tcp | HTTP or HTTPS | Inbound | REST API of the service; the desktop app's **Connect to Service** | Loopback only (`127.0.0.1`) |
| 502/tcp | Modbus TCP | Outbound | Modbus devices | n/a |
| 1883/8883 tcp | MQTT / MQTT over TLS | Outbound | MQTT brokers (drivers and northbound outputs) | n/a |
| Peer's 5080/tcp | HTTPS | Both | Redundant pair heartbeat and project sync | n/a |

The OPC UA port is a project setting (**OPC UA Server ▸ Port**, or `Server.Port` in the project file). The API
address is a service setting (see [Configuring the headless service](service-configuration.md)).

## Accounts and permissions

- **Installing** the MSI, a service, a systemd unit or a launchd daemon needs an administrator account.
- **Running** needs none: the service runs under its own low-privilege account (Linux), `LocalSystem` or an account
  you choose (Windows), or the account you choose (macOS).
- **Serial ports** on Linux need membership of the `dialout` group (Debian, Ubuntu, Raspberry Pi OS) or `uucp`
  (Fedora, Arch, SUSE).
