# Verifying the installation

Work through these checks in order after installing, and again after an upgrade. Replace `http://127.0.0.1:5080` with your
service address and `$KEY` with an API key (`$env:KEY` in PowerShell).

## The service is running

| Platform | Command | Expected |
|---|---|---|
| Linux | `systemctl is-active rizzserver` | `active` |
| Windows | `(Get-Service RizzServer).Status` | `Running` |
| macOS | `sudo launchctl print system/com.rizzdaddysolutions.rizzserver \| grep state` | `state = running` |
| Docker | `docker ps --filter name=rizzserver --format '{{.Status}}'` | `Up …` |

## The API answers

```bash
curl http://127.0.0.1:5080/health
```

```json
{"status":"ok","running":true}
```

`running` is the state of the runtime: `false` means the service is up but the runtime is stopped (`AutoStart` is
off, or someone stopped it). On Windows, use `Invoke-RestMethod http://127.0.0.1:5080/health`.

## The API key works

```bash
curl -H "Authorization: Bearer $KEY" http://127.0.0.1:5080/api/v1/runtime
```

The answer lists the runtime state, the OPC UA endpoint and the number of channels, devices and tags. `401` means the
key is wrong or revoked; after ten wrong keys from one address it is blocked for five minutes.

```powershell
Invoke-RestMethod -Headers @{ Authorization = "Bearer $env:KEY" } http://127.0.0.1:5080/api/v1/runtime
```

## The OPC UA endpoint is reachable

From the computer of an OPC UA client:

```bash
nc -vz <server> 4840                              # Linux, macOS
```

```powershell
Test-NetConnection <server> -Port 4840            # Windows
```

Then connect any OPC UA client (UaExpert, the client of your SCADA) to `opc.tcp://<server>:4840/RizzServer` and browse
`Objects ▸ RizzServer`. Channels, devices and tags appear as `ns=2;s=Channel.Device.Tag`.

## The desktop app connects

On the engineering computer: **File ▸ Connect to Service…**, address and key, **Connect**. The status bar shows
`Remote: <address>`. Close the window and connect again: the key is filled in from the secure store.

## A first project (optional)

To test end to end without hardware, install the simulator plugin from `samples/RizzServer.Plugin.Simulator` (see
`docs/PLUGINS.md`), add a channel with the Simulator driver in the desktop app, save, start the runtime and watch the
values change in the Quick Client and in your OPC UA client.

## Security review

```bash
rizzserver-service security-report
```

Lists what is exposed (anonymous OPC UA access, unencrypted endpoints, auto-accepted certificates, an API without a
key or over plain HTTP, brokers without TLS) with the fix for each item. Close what applies before the system goes
into production.
