# Configuring the headless service

The service has two kinds of configuration:

- **The project** (`config.json`): channels, devices, tags, templates, outputs, OPC UA server settings and users. It
  is edited with the desktop app (see [Connecting the desktop app](connecting-the-desktop-app.md)), through the REST
  API, or as a file (see [Running from a project file](#running-from-a-project-file)).
- **The service settings** (`service.json`): where the REST API listens, its keys and its certificate. They are
  edited in the file, with environment variables, and with the `keys` command.

Both live in the service's **data folder**, `RIZZSERVER_DATA_DIR`:

| Installation | Data folder |
|---|---|
| Windows service (`install-windows-service.ps1`) | `C:\ProgramData\RizzServer` |
| Linux systemd service | `/var/lib/rizzserver` |
| macOS launchd daemon | `/usr/local/var/rizzserver` |
| Docker | `/data` in the container (volume `rizzserver-data`) |
| Run by hand without `RIZZSERVER_DATA_DIR` | the user's application-data folder (see [Ports, paths and files](ports-and-paths.md)) |

> [!IMPORTANT]
> Every command-line tool works on the folder in `RIZZSERVER_DATA_DIR`. Set it to the service's folder (and run as the
> service's account on Linux) when you manage a service, as in the examples of this chapter.

## service.json

Created on the first run. A typical file:

```json
{
  "Urls": [ "https://0.0.0.0:5080" ],
  "ApiKeys": [
    { "Name": "default", "Role": "Admin", "Hash": "5f1c…", "Created": "2026-12-05T18:16:21Z" }
  ],
  "AutoStart": true,
  "CertificatePath": "",
  "CertificatePassword": "",
  "AllowInsecureRemote": false,
  "MaxFailedAuth": 10
}
```

| Setting | Default | Meaning |
|---|---|---|
| `Urls` | `["http://127.0.0.1:5080"]` | Addresses the REST API listens on. Loopback over HTTP, or any address over HTTPS. Several are allowed. |
| `ApiKeys` | one admin key | Keys, stored as SHA-256 hashes. Managed with `keys` (below); do not edit by hand. |
| `AutoStart` | `true` | Start the runtime (drivers and OPC UA server) when the service starts. |
| `CertificatePath` | empty | A PFX file for HTTPS. Empty: a self-signed certificate is created as `service-cert.pfx` in the data folder. |
| `CertificatePassword` | empty | Password of the PFX. Encrypted in the file on the next save; may be `${env:NAME}` or `${file:/path}`. |
| `AllowInsecureRemote` | `false` | Allow plain HTTP on a non-loopback address. Only for a TLS-terminating reverse proxy on another host. |
| `MaxFailedAuth` | `10` | Wrong keys from one address before it is blocked for five minutes. |

Restart the service after editing the file (`sudo systemctl restart rizzserver`, `Restart-Service RizzServer`,
`sudo launchctl kickstart -k system/com.rizzdaddysolutions.rizzserver`, `docker restart rizzserver`).

### Environment variables

Environment variables override the file, which suits containers and systemd drop-ins:

| Variable | Overrides | Example |
|---|---|---|
| `RIZZSERVER_DATA_DIR` | the data folder | `/var/lib/rizzserver` |
| `RIZZSERVER_API_URLS` | `Urls` (separate several with `;`) | `https://0.0.0.0:5080` |
| `RIZZSERVER_API_KEY` | adds an admin key that is never written to disk | `$(openssl rand -base64 32)` |
| `RIZZSERVER_AUTOSTART` | `AutoStart` | `false` |
| `RIZZSERVER_SECRET_KEY` | the key that encrypts passwords in `config.json` (base64, 32 bytes) | from a secrets manager |

The full list is in [Command line and environment](command-line-and-environment.md).

## API keys

Every REST call except `/health` and the OpenAPI document needs a key, sent as `Authorization: Bearer <key>` or
`X-Api-Key: <key>`. Each key has a name and a role:

| Role | Can |
|---|---|
| `Viewer` | Read configuration, status, tags, logs |
| `Operator` | Also write tag values and run commissioning tests |
| `Admin` | Everything: change the project, start and stop the runtime, manage keys |

The desktop app needs an **Admin** key to edit a project and an Operator key to write values from the Quick Client.

### Manage keys from the command line

```bash
# Linux (as the service account)
sudo -u rizzserver env RIZZSERVER_DATA_DIR=/var/lib/rizzserver /opt/rizzserver/rizzserver-service keys list
sudo -u rizzserver env RIZZSERVER_DATA_DIR=/var/lib/rizzserver /opt/rizzserver/rizzserver-service keys create engineering Admin
sudo -u rizzserver env RIZZSERVER_DATA_DIR=/var/lib/rizzserver /opt/rizzserver/rizzserver-service keys revoke default
sudo systemctl restart rizzserver
```

```powershell
# Windows (PowerShell as Administrator)
$env:RIZZSERVER_DATA_DIR = 'C:\ProgramData\RizzServer'
$svc = 'C:\Program Files\RizzServer Service\rizzserver-service.exe'
& $svc keys list
& $svc keys create engineering Admin
& $svc keys revoke default
Restart-Service RizzServer
```

`keys create` prints the new key once. Keys changed from the command line take effect when the service restarts;
**restart it straight away**, because the running service would otherwise overwrite the file with its own list the
next time it saves its settings.

### Manage keys through the API

Changes through the API take effect at once, with no restart:

```bash
KEY=<an admin key>
curl -H "Authorization: Bearer $KEY" http://127.0.0.1:5080/api/v1/security/keys
curl -X POST -H "Authorization: Bearer $KEY" -H "Content-Type: application/json" \
     -d '{"name":"grafana","role":"Viewer"}' http://127.0.0.1:5080/api/v1/security/keys
curl -X DELETE -H "Authorization: Bearer $KEY" http://127.0.0.1:5080/api/v1/security/keys/grafana
```

> [!TIP]
> Give every person and every system its own key (`engineering-anna`, `grafana`, `mes`). A key can then be revoked
> without disturbing the others, and the audit log shows who changed what.

## Exposing the API on the network

Out of the box the API listens on `http://127.0.0.1:5080`, reachable only from the same computer. To configure the
service from the desktop app on another computer, choose one of these three ways. The service refuses to start on a
non-loopback address over plain HTTP, so the key never crosses the network in clear text by mistake.

| Way | Effort | Best for |
|---|---|---|
| A. SSH tunnel | None on the server | Occasional engineering access; servers you already reach with SSH |
| B. Built-in HTTPS | One setting | Small sites; you trust the certificate on each engineering computer |
| C. Reverse proxy with a real certificate | A proxy | Permanent installations, many users, company certificates |

### A. SSH tunnel (no change on the server)

Leave the API on loopback and forward a local port to it over SSH. From the engineering computer (Windows 10 and
newer, macOS and Linux all include `ssh`):

```bash
ssh -N -L 5080:127.0.0.1:5080 <user>@<server>
```

While this runs, the desktop app connects to `http://127.0.0.1:5080` and the traffic travels encrypted inside SSH.

### B. Built-in HTTPS

Set an `https://` address in `service.json` (or `RIZZSERVER_API_URLS`) and restart:

```json
"Urls": [ "https://0.0.0.0:5080" ]
```

On the first start the service creates a self-signed certificate (`service-cert.pfx`, valid two years and replaced
with a new one at the first start within 30 days of expiry, when it has to be trusted again) for `localhost`, `127.0.0.1` and the computer's host name. The desktop app asks you to trust it the first
time it connects, showing its fingerprint to compare with the server's (see
[Trusting a self-signed certificate](connecting-the-desktop-app.md#trusting-a-self-signed-certificate)). Other
clients (curl, scripts) need it in their computer's certificate store, or `curl -k` for a quick test.

To use a certificate from your company's certificate authority instead, export it with its private key as a PFX file,
place it in the data folder, and name it:

```json
"CertificatePath": "/var/lib/rizzserver/gateway01.pfx",
"CertificatePassword": "${env:RIZZ_CERT_PASSWORD}"
```

### C. Reverse proxy

Keep the API on `http://127.0.0.1:5080` and let a web server on the same computer terminate TLS with a real
certificate. Because the service itself still listens on loopback, no service setting changes. With
[Caddy](https://caddyserver.com), which fetches a Let's Encrypt or internal-CA certificate by itself:

```text
gateway01.example.com {
    reverse_proxy 127.0.0.1:5080 {
        flush_interval -1
    }
}
```

With nginx:

```nginx
server {
    listen 443 ssl;
    server_name gateway01.example.com;
    ssl_certificate     /etc/ssl/certs/gateway01.pem;
    ssl_certificate_key /etc/ssl/private/gateway01.key;

    location / {
        proxy_pass http://127.0.0.1:5080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_buffering off;            # live values (Server-Sent Events) must not be buffered
        proxy_read_timeout 1h;
    }
}
```

The desktop app then connects to `https://gateway01.example.com`. Only when the proxy runs on **another** computer
does the service have to listen on a network address over HTTP: then set `"AllowInsecureRemote": true` and make sure
only the proxy can reach port 5080 (firewall).

## OPC UA endpoint and security

The OPC UA server is part of the project, so it is configured from the desktop app (**OPC UA Server** in the project
tree) or the API (`PUT /api/v1/server`):

- **Port**: 4840 by default. Change it when another OPC UA server already uses 4840.
- **Endpoint**: `opc.tcp://<host>:<port>/RizzServer`.
- **Security**: new projects accept unsecured connections, anonymous users and every client certificate, so that the
  first test works. Before production, run the security review and apply its fixes:

```bash
rizz security-report        # what is exposed, with the fix for each item
rizz harden                 # applies the OPC UA fixes; creates an admin user and prints its password once
```

(`rizz` is the alias from [Installing on Linux](linux.md#3-create-the-first-api-key); on other systems run
`rizzserver-service` with `RIZZSERVER_DATA_DIR` set.)

## Running from a project file

For configuration as code, the service can run a project straight from a JSON or YAML file kept in Git. It validates
the file at startup, reloads it when it changes, and refuses edits through the API:

```bash
rizzserver-service export project.yaml          # from an existing project; secrets become ${env:NAME} references
rizzserver-service validate project.yaml
rizzserver-service --config /etc/rizzserver/project.yaml
```

For a systemd service, change `ExecStart` with `sudo systemctl edit rizzserver`:

```ini
[Service]
ExecStart=
ExecStart=/opt/rizzserver/rizzserver-service --config /etc/rizzserver/project.yaml
Environment=RIZZ_BROKER_PASSWORD=...
```

## Keeping secrets safe

- Driver, output and peer passwords in `config.json` are encrypted (AES-256-GCM) with the key in `secret.key` in the
  data folder, or in `RIZZSERVER_SECRET_KEY`. **Back up `secret.key` with the project**: without it the passwords
  cannot be read.
- `service.json`, `secret.key` and the certificate are readable only by the service's account on Linux and macOS.
- API keys are stored only as hashes. A lost key is replaced, never recovered.
