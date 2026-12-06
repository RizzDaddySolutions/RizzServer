# Upgrades, backups and removal

## What to back up

Everything that makes up an installation is in its data folder. Back up the whole folder; these files matter most:

| File | Contents | Without it |
|---|---|---|
| `config.json` | The project: channels, devices, tags, templates, outputs, OPC UA settings and users | Configuration is lost |
| `secret.key` | Key that encrypts the passwords in `config.json` | Driver and output passwords must be entered again |
| `service.json` | API addresses, key hashes, certificate settings (service only) | Keys must be created again |
| `pki/` | OPC UA application certificate and trusted client certificates | Clients must trust the server again |
| `pki-client/` | Certificate of the OPC UA client and the trusted server certificates of OPC UA client channels | Remote OPC UA servers must trust RizzServer's client again, and their certificates must be trusted again |
| `service-cert.pfx` | Self-signed HTTPS certificate (service only) | Engineering computers must trust a new one |
| `audit.log` | Tamper-evident audit trail | History of changes |
| `plugins/` | Driver plugins installed in the data folder | Plugins must be installed again |

### Back up

```bash
# Linux
sudo tar -czf rizzserver-backup-$(date +%F).tar.gz -C /var/lib rizzserver

# macOS
sudo tar -czf rizzserver-backup-$(date +%F).tar.gz -C /usr/local/var rizzserver

# Docker
docker run --rm -v rizzserver-data:/data -v "$PWD":/backup alpine tar -czf /backup/rizzserver-backup.tar.gz -C /data .
```

```powershell
# Windows service
Compress-Archive C:\ProgramData\RizzServer "rizzserver-backup-$(Get-Date -Format yyyy-MM-dd).zip"
# Desktop app
Compress-Archive "$env:APPDATA\RizzServer" "rizzserver-desktop-backup.zip"
```

The files can be copied while the service runs. For a project kept as code, `rizzserver-service export project.yaml`
writes a reviewable file without secrets.

### Restore

Stop the service, put the files back into the data folder (owned by the service account on Linux:
`sudo chown -R rizzserver:rizzserver /var/lib/rizzserver`), and start it again.

## Upgrade

Upgrades keep the data folder; only the program is replaced. Build the new packages first (see
[Building the packages](building-packages.md)), back up, then:

**Windows desktop app**: run the new MSI. It replaces the older version in place.

**Windows service** (PowerShell as Administrator):

```powershell
Stop-Service RizzServer
Expand-Archive .\RizzServer.Service-1.1.0-win-x64.zip -DestinationPath 'C:\Program Files\RizzServer Service' -Force
Start-Service RizzServer
```

**Linux service**:

```bash
sudo systemctl stop rizzserver
sudo rm -rf /opt/rizzserver.old && sudo mv /opt/rizzserver /opt/rizzserver.old
sudo mkdir /opt/rizzserver
sudo tar -xzf RizzServer.Service-1.1.0-linux-x64.tar.gz -C /opt/rizzserver
sudo chown -R root:root /opt/rizzserver
sudo systemctl start rizzserver
```

To roll back, stop the service, swap `/opt/rizzserver.old` back, and start it.

**macOS service**:

```bash
sudo launchctl bootout system/com.rizzdaddysolutions.rizzserver
sudo rm -rf /usr/local/rizzserver && sudo mkdir /usr/local/rizzserver
sudo tar -xzf RizzServer.Service-1.1.0-osx-arm64.tar.gz -C /usr/local/rizzserver
sudo xattr -dr com.apple.quarantine /usr/local/rizzserver
sudo codesign --force --sign - /usr/local/rizzserver/rizzserver-service
sudo launchctl bootstrap system /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist
```

**Docker**: rebuild the image and recreate the container (see [Installing with Docker](docker.md#update)).

**Portable desktop app** (all platforms): replace the program folder.

After an upgrade, run the checks in [Verifying the installation](verifying.md). Projects saved by older versions are
migrated automatically when they are loaded.

> [!NOTE]
> On macOS, the Keychain asks once more whether the new build of the desktop app may read the saved API keys. Choose
> **Always Allow**.

## Removal

Each installation chapter ends with the commands that remove it: [Windows](windows.md#remove), [Linux](linux.md#remove),
[macOS](macos.md#remove). Removing the program never deletes the data folder; delete it yourself only when the
project, keys and certificates are no longer needed.

To remove the API keys saved by the desktop app, use **Forget saved key** in **Connect to Service** for each address,
or the commands in [Where the key is stored](connecting-the-desktop-app.md#where-the-key-is-stored).
