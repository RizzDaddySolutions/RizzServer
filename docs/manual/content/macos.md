# Installing on macOS

On macOS the headless service runs as a **launchd** daemon and the desktop app from the user's Applications area.
Use `osx-arm64` packages on Apple silicon (M1 and newer) and `osx-x64` on Intel Macs. Check which you have with
`uname -m` (`arm64` or `x86_64`).

## Before you start: unsigned programs

The RizzServer packages are not notarized by Apple. Two commands make them acceptable to macOS; run them on every
folder you unpack (shown in the steps below):

```bash
xattr -dr com.apple.quarantine <folder>                  # files downloaded with a browser are quarantined by Gatekeeper
codesign --force --sign - <folder>/<program>      # Apple silicon only runs signed code: sign it ad hoc
```

Packages built on the same Mac are not quarantined and are already signed ad hoc, so both commands are harmless
there.

## Install the headless service (launchd)

### 1. Unpack the program and create the data folder

```bash
sudo mkdir -p /usr/local/rizzserver /usr/local/var/rizzserver /usr/local/var/log
sudo tar -xzf RizzServer.Service-1.0.0-osx-arm64.tar.gz -C /usr/local/rizzserver
sudo xattr -dr com.apple.quarantine /usr/local/rizzserver
sudo codesign --force --sign - /usr/local/rizzserver/rizzserver-service
sudo chown -R "$(whoami)" /usr/local/var/rizzserver
```

The daemon runs under your account in this chapter (it needs no administrator rights to run). To use a dedicated
account instead, create a standard user in **System Settings ▸ Users & Groups**, give it the data folder with
`sudo chown -R <user> /usr/local/var/rizzserver`, and put its short name in the plist in step 3.

### 2. Create the first API key

```bash
RIZZSERVER_DATA_DIR=/usr/local/var/rizzserver /usr/local/rizzserver/rizzserver-service keys list
```

The first line, `(first run: created admin key 'default': <key>)`, shows the admin key. **Save it now**: only its
hash is stored.

### 3. Install the launchd daemon

The daemon definition is `deploy/com.rizzdaddysolutions.rizzserver.plist` in the repository:

```bash
sudo curl -fsSL -o /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist \
  https://raw.githubusercontent.com/RizzDaddySolutions/RizzServer/main/deploy/com.rizzdaddysolutions.rizzserver.plist
sudo sed -i '' "s/RIZZSERVER_USER/$(whoami)/" /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist
sudo chown root:wheel /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist
sudo chmod 644 /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist
sudo launchctl bootstrap system /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist
```

It starts `rizzserver-service` at boot with `RIZZSERVER_DATA_DIR=/usr/local/var/rizzserver`, restarts it after a
crash, and writes its output to `/usr/local/var/log/rizzserver.log`.

### 4. Check it

```bash
sudo launchctl print system/com.rizzdaddysolutions.rizzserver | grep -E 'state|pid'
curl http://127.0.0.1:5080/health
tail -f /usr/local/var/log/rizzserver.log
```

### Everyday commands

```bash
sudo launchctl kickstart -k system/com.rizzdaddysolutions.rizzserver     # restart
sudo launchctl bootout system/com.rizzdaddysolutions.rizzserver          # stop and unload
sudo launchctl bootstrap system /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist   # load and start
```

Service settings are in `/usr/local/var/rizzserver/service.json` (see
[Configuring the headless service](service-configuration.md)). For environment variables, add them to the
`EnvironmentVariables` dictionary of the plist, then `bootout` and `bootstrap` again.

### Firewall

If the macOS firewall is on (**System Settings ▸ Network ▸ Firewall**), allow incoming connections for the program:

```bash
sudo /usr/libexec/ApplicationFirewall/socketfilterfw --add /usr/local/rizzserver/rizzserver-service
sudo /usr/libexec/ApplicationFirewall/socketfilterfw --unblockapp /usr/local/rizzserver/rizzserver-service
```

## Install the desktop app

```bash
mkdir -p ~/Applications/RizzServer
tar -xzf RizzServer-1.0.0-osx-arm64.tar.gz -C ~/Applications/RizzServer
xattr -dr com.apple.quarantine ~/Applications/RizzServer
codesign --force --sign - ~/Applications/RizzServer/RizzServer
~/Applications/RizzServer/RizzServer
```

The package is a plain program folder rather than an `.app` bundle, so it starts from Terminal (or from a Finder
double-click on `RizzServer`, which opens a Terminal window beside it). The app keeps its project and settings in
`~/Library/Application Support/RizzServer`.

Serial adapters appear as `/dev/tty.usbserial-…` or `/dev/tty.usbmodem…`; list them with `ls /dev/tty.*`. Most
USB-serial adapters need the vendor's driver (FTDI, Prolific, Silicon Labs CP210x, WCH CH34x).

> [!NOTE]
> The desktop app stores API keys in your login **Keychain**. The first time it reads a saved key, and again after you
> replace the program with a new build, macOS asks whether RizzServer may use the item: choose **Always Allow**.

## Remove

```bash
sudo launchctl bootout system/com.rizzdaddysolutions.rizzserver
sudo rm /Library/LaunchDaemons/com.rizzdaddysolutions.rizzserver.plist
sudo rm -rf /usr/local/rizzserver /usr/local/var/log/rizzserver.log
sudo rm -rf /usr/local/var/rizzserver          # only if you no longer need the project, keys and certificates
rm -rf ~/Applications/RizzServer
```
