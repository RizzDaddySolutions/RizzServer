# Ports, paths and files

## Ports

| Port | Protocol | Used by | Configured in |
|---|---|---|---|
| 4840/tcp | OPC UA binary (`opc.tcp`) | OPC UA server | Project: **OPC UA Server ▸ Port** (`Server.Port`) |
| 5080/tcp | HTTP on loopback, or HTTPS | REST API of the service | `service.json`: `Urls`, or `RIZZSERVER_API_URLS` |

## Data folder

Without `RIZZSERVER_DATA_DIR`, each program uses the per-user application-data folder of the account it runs as:

| Platform | Default data folder |
|---|---|
| Windows | `%AppData%\RizzServer` (`C:\Users\<user>\AppData\Roaming\RizzServer`) |
| Linux | `~/.config/RizzServer` (or `$XDG_CONFIG_HOME/RizzServer`) |
| macOS | `~/Library/Application Support/RizzServer` |

The service installations in this manual set an explicit folder instead:

| Installation | `RIZZSERVER_DATA_DIR` |
|---|---|
| Windows service | `C:\ProgramData\RizzServer` |
| Linux systemd service | `/var/lib/rizzserver` |
| macOS launchd daemon | `/usr/local/var/rizzserver` |
| Docker | `/data` |

## Files in the data folder

| File | Written by | Contents |
|---|---|---|
| `config.json` | App and service | The project. Passwords encrypted (`enc:v1:…`). |
| `secret.key` | App and service | AES-256 key for the passwords in `config.json` (owner-only on Linux and macOS). |
| `service.json` | Service | API addresses, API key hashes, HTTPS certificate settings. |
| `service-cert.pfx` | Service | Self-signed HTTPS certificate, when HTTPS is on and no `CertificatePath` is set. |
| `pki/` | App and service | OPC UA application instance certificate, trusted and rejected client certificates. |
| `pki-client/` | App and service | Certificate of RizzServer's OPC UA client (used by OPC UA client channels), and the trusted and rejected certificates of the servers those channels connect to. |
| `audit.log` | Service | Hash-chained audit trail (`rizzserver-service audit verify`). |
| `ui-settings.json` | App | Theme, window sizes and positions, pane sizes, last service address. **No API keys.** |
| `plugins/` | You | Driver plugins (also searched next to the program). |

## Program folders

| Installation | Program folder |
|---|---|
| Windows MSI (desktop app) | `C:\Program Files\RizzServer` |
| Windows service | `C:\Program Files\RizzServer Service` (your choice) |
| Linux service | `/opt/rizzserver` |
| Linux desktop app | `~/.local/opt/rizzserver` |
| macOS service | `/usr/local/rizzserver` |
| macOS desktop app | `~/Applications/RizzServer` |
| Docker | `/app` in the container |

## Service definitions

| Platform | Name | Definition |
|---|---|---|
| Windows | `RizzServer` | `deploy/install-windows-service.ps1` (registry: `HKLM\SYSTEM\CurrentControlSet\Services\RizzServer`) |
| Linux | `rizzserver.service` | `deploy/rizzserver.service` → `/etc/systemd/system/` |
| macOS | `com.rizzdaddysolutions.rizzserver` | `deploy/com.rizzdaddysolutions.rizzserver.plist` → `/Library/LaunchDaemons/` |
| Docker | `rizzserver` | `Dockerfile`, `deploy/docker-compose.yml` |

## Saved API keys (desktop app)

| Platform | Store | Name |
|---|---|---|
| Windows | Credential Manager | `RizzServer:<address>` |
| macOS | Login Keychain | service `RizzServer`, account `<address>` |
| Linux | Secret Service | attributes `service=RizzServer`, `account=<address>` |
