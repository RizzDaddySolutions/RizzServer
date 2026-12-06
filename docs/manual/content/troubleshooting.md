# Troubleshooting

## The service does not start

Read the error first: `journalctl -u rizzserver -n 50` (Linux), `/usr/local/var/log/rizzserver.log` (macOS),
`docker logs rizzserver` (Docker), or run the program in a console with the service's data folder (Windows, or any
platform).

| Message | Cause | Fix |
|---|---|---|
| *The API would listen on a non-loopback address over plain HTTP …* | `Urls` has `http://0.0.0.0` or a network address | Use `https://…`, keep `http://127.0.0.1` behind an SSH tunnel or a local reverse proxy, or set `AllowInsecureRemote` for a remote proxy ([Exposing the API](service-configuration.md#exposing-the-api-on-the-network)) |
| *The API has no key but is configured to listen on a non-loopback address* | All keys were revoked | `keys create admin Admin`, or set `RIZZSERVER_API_KEY` |
| *Address already in use* (5080) | Another program, or a second copy of the service | Stop the other program, or change `Urls` |
| OPC UA *address already in use* (4840) | The desktop app's runtime, another OPC UA server | Stop it, or change the project's OPC UA port |
| *Permission denied* on the data folder | The data folder belongs to another account | `sudo chown -R rizzserver:rizzserver /var/lib/rizzserver` |
| *Couldn't find a valid ICU package* | ICU missing on Linux | Install `libicu` ([Linux](linux.md#install-the-operating-system-libraries)) |
| Killed at once on macOS (`zsh: killed`) | Unsigned program on Apple silicon | `codesign --force --sign - <program>` ([macOS](macos.md#before-you-start-unsigned-programs)) |
| *cannot be opened because the developer cannot be verified* | Gatekeeper quarantine | `xattr -dr com.apple.quarantine <folder>` |

## The first API key was lost

Keys are stored as hashes, so a lost key cannot be shown. Create a new one and revoke the old:

```bash
rizz keys create admin2 Admin        # rizz = the alias from the Linux chapter
rizz keys revoke default
sudo systemctl restart rizzserver
```

If the first start failed (for example because of a wrong `Urls` value), the first key was created but never
printed. The same two commands fix it.

## The desktop app cannot connect

| Message in **Connect to Service** | Cause | Fix |
|---|---|---|
| *The service rejected the API key* | Wrong, revoked or Viewer-only key; or the address is blocked after ten wrong keys | Check with `keys list`; wait five minutes after repeated failures |
| *The service rejected the saved API key …* | The saved key was revoked or replaced | Type the current key; it replaces the saved one |
| Connection refused, timed out | The API listens on loopback only, a firewall blocks 5080, the service is down | Use an SSH tunnel or set up HTTPS; open the port; check the service |
| *The service's certificate was not trusted* | **Trust this certificate?** was cancelled | Connect again, check the fingerprint on the server and choose **Trust and connect** ([details](connecting-the-desktop-app.md#trusting-a-self-signed-certificate)) |
| **Certificate changed** | The service has a new certificate (renewed or replaced), or something intercepts the connection | Compare the new fingerprint with the server's before trusting it |
| *Stop the local runtime before connecting to a service* | The app's own runtime is running | **Stop Runtime**, then connect |

## Saving to a service fails with "does not support these settings"

The desktop app is newer than the service. Settings that the older service does not know are left out automatically
when they still have their default value. The message lists the ones you changed, which that service would lose.
Update the service (see [Upgrades, backups and removal](maintenance.md#upgrade)), or set those settings back to their
defaults and save again.

## The key is asked for every time

- **Remember the key on this computer** was cleared, or is greyed out: the app found no secure store (Linux without a
  keyring; see [When no secure store is available](connecting-the-desktop-app.md#when-no-secure-store-is-available)).
- The address differs from the one the key was saved for (`gateway01` versus `gateway01.example.com`, `http` versus
  `https`, another port). Keys are saved per address.
- The event log says *The key could not be saved in …*: the keyring was locked or refused the item. Unlock it (sign
  out and in again on Linux) and connect once more.

## OPC UA clients cannot connect

- Check the port from the client (`Test-NetConnection <server> -Port 4840`, `nc -vz <server> 4840`) and the firewall
  rules of the installation chapter.
- Use the endpoint `opc.tcp://<server>:<port>/RizzServer` with the host name or IP address the client can reach.
- After `harden`, unsecured connections and anonymous access are off: choose *Sign & Encrypt*, log in with a user, and
  trust the client's certificate on the server (it lands in `pki/rejected`; move it to `pki/trusted`).

## Serial ports

- **Linux**: `Permission denied` on `/dev/ttyUSB0` means the account is not in `dialout` (or `uucp`). Add it and
  restart the service (or sign in again for the desktop app). List ports with `ls -l /dev/ttyUSB* /dev/ttyACM*`.
- **Windows**: the port name is in **Device Manager ▸ Ports (COM & LPT)**.
- **macOS**: use `/dev/tty.usbserial-…`; install the adapter vendor's driver if no device appears.
- **Docker**: map the device into the container (see [Serial devices](docker.md#serial-devices)).
