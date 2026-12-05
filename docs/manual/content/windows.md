# Installing on Windows

On Windows the desktop app is installed with the MSI, and the headless service from its portable archive as a
Windows service. Run the commands in this chapter in **PowerShell**; the ones that change the system need
*Run as Administrator*.

## Install the desktop app (MSI)

1. Copy `RizzServer-<version>-x64.msi` to the computer and double-click it, or install it silently:

   ```powershell
   msiexec /i RizzServer-1.0.0-x64.msi /qn /l*v rizzserver-install.log
   ```

2. Start **RizzServer** from the Start menu.

The MSI installs per machine into `C:\Program Files\RizzServer`, adds a Start menu shortcut, and upgrades an older
version in place. Your project and settings live in `%AppData%\RizzServer` and are never touched by an upgrade or an
uninstall.

The first time the runtime starts, **Windows Defender Firewall** may ask whether RizzServer may accept connections.
Allow it on the networks where OPC UA clients connect, or open the port yourself (as Administrator):

```powershell
New-NetFirewallRule -DisplayName "RizzServer OPC UA" -Direction Inbound -Protocol TCP -LocalPort 4840 -Action Allow -Profile Domain,Private
```

### Portable desktop app

Without the MSI, extract `RizzServer-<version>-win-x64.zip` anywhere (a USB stick works too) and run
`RizzServer.exe`. To keep the project beside the program, start it with a data folder of its own:

```powershell
$env:RIZZSERVER_DATA_DIR = "$PWD\data"; .\RizzServer.exe
```

## Install the headless service

The repository contains `deploy/install-windows-service.ps1`, which registers the service, points it at a data
folder of its own (`C:\ProgramData\RizzServer`), sets it to restart after a failure, and prints the first API key.

1. Extract the service package into its program folder (as Administrator):

   ```powershell
   $dest = 'C:\Program Files\RizzServer Service'
   New-Item -ItemType Directory -Force $dest | Out-Null
   Expand-Archive .\RizzServer.Service-1.0.0-win-x64.zip -DestinationPath $dest -Force
   ```

2. Register and start the service:

   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass
   .\deploy\install-windows-service.ps1 -Path 'C:\Program Files\RizzServer Service' -DataDir 'C:\ProgramData\RizzServer'
   ```

3. **Save the API key** the script prints, on the line `(first run: created admin key 'default': <key>)`. Only a hash is
   stored, so the key cannot be shown again; a lost key is replaced with `keys create` (see
   [API keys](service-configuration.md#api-keys)).

4. Check it:

   ```powershell
   Get-Service RizzServer
   Invoke-RestMethod http://127.0.0.1:5080/health
   ```

The service is named **RizzServer** (display name *RizzServer OPC UA gateway*), starts automatically at boot and runs
as `LocalSystem`. Manage it like any other service:

```powershell
Restart-Service RizzServer
Stop-Service RizzServer
Start-Service RizzServer
```

If the service stops right after starting, look in **Event Viewer ▸ Windows Logs ▸ Application**, or run the program
in a console with the service's data folder to see the error directly (stop the service first):

```powershell
$env:RIZZSERVER_DATA_DIR = 'C:\ProgramData\RizzServer'
& 'C:\Program Files\RizzServer Service\rizzserver-service.exe'
```

> [!TIP]
> To run the service under a dedicated account instead of `LocalSystem`, create the account, give it modify rights on
> `C:\ProgramData\RizzServer`, and set it with
> `sc.exe config RizzServer obj= ".\rizzsvc" password= "<password>"`.

### Run commands against the service's data

Command-line tools (`keys`, `audit`, `export`, `harden`, …) work on the data folder named by `RIZZSERVER_DATA_DIR`.
Point your shell at the service's folder first, or you will be looking at your own `%AppData%\RizzServer`:

```powershell
$env:RIZZSERVER_DATA_DIR = 'C:\ProgramData\RizzServer'
& 'C:\Program Files\RizzServer Service\rizzserver-service.exe' keys list
```

### Open the firewall

OPC UA clients on other computers need port 4840. The REST API listens on loopback only until you configure HTTPS
(see [Exposing the API on the network](service-configuration.md#exposing-the-api-on-the-network)); open its port
only then:

```powershell
New-NetFirewallRule -DisplayName "RizzServer OPC UA" -Direction Inbound -Protocol TCP -LocalPort 4840 -Action Allow
New-NetFirewallRule -DisplayName "RizzServer API (HTTPS)" -Direction Inbound -Protocol TCP -LocalPort 5080 -Action Allow
```

## OPC DA on Windows

The OPC DA driver reads classic OPC servers through the *OPC Core Components* (install the redistributable from the
OPC Foundation). Their Automation wrapper is 32-bit, so build the desktop app or service for `win-x86` when you need
OPC DA:

```powershell
dotnet publish RizzServer.Service -c Release -r win-x86 --self-contained true -o artifacts\portable\RizzServer.Service-win-x86
```

## Remove

```powershell
# Desktop app: Settings > Apps > RizzServer > Uninstall, or
msiexec /x RizzServer-1.0.0-x64.msi /qn

# Service (as Administrator); the data folder is kept
.\deploy\install-windows-service.ps1 -Uninstall
Remove-Item 'C:\Program Files\RizzServer Service' -Recurse -Force
```
