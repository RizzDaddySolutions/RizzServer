# Command line and environment

## rizzserver-service

Run with no command, the program starts the service: the runtime, the OPC UA server and the REST API. The commands
below work on the data folder in `RIZZSERVER_DATA_DIR` and exit.

| Command | Does |
|---|---|
| `rizzserver-service` | Run the service (console, Windows service, systemd or launchd) |
| `rizzserver-service --config <file>` | Run from a JSON or YAML project file, reloading it when it changes |
| `rizzserver-service --urls <url>` | Listen on this address, ignoring `Urls` (ASP.NET Core option; no built-in certificate) |
| `keys list` | List API keys (name, role, date). On the first run, creates and prints the admin key. |
| `keys create <name> [Viewer\|Operator\|Admin]` | Create a key and print it once (default role `Viewer`) |
| `keys revoke <name>` | Delete a key |
| `export <file> [--with-secrets]` | Write the project as JSON or YAML (by extension); secrets become `${env:NAME}` references |
| `validate <file>` | Check a project file; exit code 1 with the problems listed |
| `diff <file> [<file2>]` | What applying a file would change, against the stored project or another file |
| `apply <file> [--dry-run]` | Replace the stored project with the file |
| `schema` | Print the JSON Schema of the project file |
| `security-report` | List exposures and their fixes |
| `harden` | Apply the OPC UA security fixes; creates an admin user and prints its password once |
| `audit tail [count]` | Print the latest audit entries |
| `audit verify` | Check the audit log's hash chain |
| `plugins` | List driver plugins with their state and SHA-256 |

Run commands as the service's account with its data folder, for example on Linux:

```bash
sudo -u rizzserver env RIZZSERVER_DATA_DIR=/var/lib/rizzserver /opt/rizzserver/rizzserver-service keys list
```

## RizzServer (desktop app)

The desktop app takes no command-line options. It honours `RIZZSERVER_DATA_DIR`, which makes a portable
installation keep its project beside the program:

```bash
RIZZSERVER_DATA_DIR="$PWD/data" ./RizzServer
```

```powershell
$env:RIZZSERVER_DATA_DIR = "$PWD\data"; .\RizzServer.exe
```

## Environment variables

| Variable | Read by | Meaning |
|---|---|---|
| `RIZZSERVER_DATA_DIR` | App, service | Data folder (project, settings, certificates, logs) |
| `RIZZSERVER_API_URLS` | Service | API addresses, `;`-separated; overrides `Urls` |
| `RIZZSERVER_API_KEY` | Service | An extra admin key, never written to disk |
| `RIZZSERVER_AUTOSTART` | Service | `true` or `false`: start the runtime with the process |
| `RIZZSERVER_SECRET_KEY` | App, service | Base64 32-byte key for the passwords in `config.json` (instead of `secret.key`) |
| `ASPNETCORE_URLS` | Service | Same as `--urls` |

Values in the project and in `CertificatePassword` can refer to the environment or to a file instead of holding a
secret: `${env:RIZZ_BROKER_PASSWORD}`, `${file:/run/secrets/broker}`.
