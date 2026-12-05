# Installing on Linux

This chapter installs the headless service as a **systemd** service under its own system account, and the desktop
app for a desktop user. The commands are for Debian, Ubuntu and Raspberry Pi OS (`apt`); the equivalents for Red
Hat, Rocky, AlmaLinux and Fedora (`dnf`) and SUSE (`zypper`) are given where they differ. Replace `linux-x64` with
`linux-arm64` on Arm computers such as a Raspberry Pi 4 or 5.

## Install the operating-system libraries

The packages carry their own .NET runtime, but use the system's ICU (international text), OpenSSL and CA
certificates.

```bash
# Debian, Ubuntu, Raspberry Pi OS
sudo apt update
sudo apt install -y ca-certificates tzdata libicu-dev libssl3

# Red Hat, Rocky, AlmaLinux, Fedora
sudo dnf install -y ca-certificates tzdata libicu openssl-libs

# SUSE Linux Enterprise, openSUSE: also install the libicu package of your release (zypper search libicu)
sudo zypper install -y ca-certificates timezone libopenssl3
```

> [!NOTE]
> `libicu-dev` is named because it pulls in the right `libicuNN` runtime on every Debian and Ubuntu release (it is
> `libicu74` on Ubuntu 24.04, `libicu72` on Debian 12, `libicu70` on Ubuntu 22.04). Install that package alone if you
> prefer. On Ubuntu 24.04 the OpenSSL package is `libssl3t64`; `apt` picks it for `libssl3`.

The desktop app also needs the X11 and font libraries (present on every desktop installation; listed for minimal
ones):

```bash
sudo apt install -y libx11-6 libice6 libsm6 libfontconfig1     # Debian, Ubuntu
sudo dnf install -y libX11 libICE libSM fontconfig             # Red Hat, Fedora
```

## Install the headless service (systemd)

### 1. Create the service account

```bash
sudo useradd --system --home /var/lib/rizzserver --create-home --shell /usr/sbin/nologin rizzserver
sudo usermod -aG dialout rizzserver      # serial ports; use "uucp" instead of "dialout" on Fedora, Arch and SUSE
```

`/var/lib/rizzserver` becomes the service's data folder: project, API keys, certificates, logs.

### 2. Unpack the program

```bash
sudo mkdir -p /opt/rizzserver
sudo tar -xzf RizzServer.Service-1.0.0-linux-x64.tar.gz -C /opt/rizzserver
sudo chown -R root:root /opt/rizzserver
sudo chmod 755 /opt/rizzserver/rizzserver-service
```

The program folder belongs to `root` and is read-only for the service, so the service cannot modify its own code.

### 3. Create the first API key

Run the program once as the service account, with the service's data folder. The first run creates the settings
file and an **admin API key**, and prints the key:

```bash
sudo -u rizzserver env RIZZSERVER_DATA_DIR=/var/lib/rizzserver /opt/rizzserver/rizzserver-service keys list
```

```text
(first run: created admin key 'default': 3q2-7Yb0…)
default              Admin     created 2026-12-05
```

> [!WARNING]
> Copy the key now and keep it in your password manager. Only its hash is stored; it cannot be shown again. You
> will type it once in the desktop app, which then remembers it securely.

A shell alias saves typing for the commands that follow:

```bash
alias rizz='sudo -u rizzserver env RIZZSERVER_DATA_DIR=/var/lib/rizzserver /opt/rizzserver/rizzserver-service'
rizz keys list
```

### 4. Install the systemd unit

The unit file is `deploy/rizzserver.service` in the repository. Copy it from a checkout, or download it:

```bash
sudo curl -fsSL -o /etc/systemd/system/rizzserver.service \
  https://raw.githubusercontent.com/RizzDaddySolutions/RizzServer/main/deploy/rizzserver.service
sudo systemctl daemon-reload
sudo systemctl enable --now rizzserver
```

The unit runs `/opt/rizzserver/rizzserver-service` as `rizzserver` with
`RIZZSERVER_DATA_DIR=/var/lib/rizzserver`, restarts it five seconds after a failure, reports readiness to systemd
(`Type=notify`) and makes the rest of the file system read-only for it.

### 5. Check it

```bash
systemctl status rizzserver
journalctl -u rizzserver -n 50 --no-pager
curl http://127.0.0.1:5080/health
```

`/health` answers `{"status":"ok","running":true}` once the runtime is up. Follow the log live with
`journalctl -u rizzserver -f`.

### Everyday commands

```bash
sudo systemctl restart rizzserver
sudo systemctl stop rizzserver
sudo systemctl disable --now rizzserver     # stop and do not start at boot
```

### Change service settings

Settings that belong to the service (API address, HTTPS) are in `/var/lib/rizzserver/service.json`; see
[Configuring the headless service](service-configuration.md). For environment variables, add a drop-in instead of
editing the unit:

```bash
sudo systemctl edit rizzserver
```

```ini
[Service]
Environment=RIZZSERVER_API_URLS=https://0.0.0.0:5080
```

```bash
sudo systemctl restart rizzserver
```

### Open the firewall

```bash
# Ubuntu, Debian (ufw)
sudo ufw allow 4840/tcp comment 'RizzServer OPC UA'
sudo ufw allow 5080/tcp comment 'RizzServer API (HTTPS only)'

# Red Hat, Rocky, AlmaLinux, Fedora, SUSE (firewalld)
sudo firewall-cmd --permanent --add-port=4840/tcp
sudo firewall-cmd --permanent --add-port=5080/tcp
sudo firewall-cmd --reload
```

Open 5080 only after the API is set up for HTTPS: until then it listens on `127.0.0.1` and is not reachable anyway.

### SELinux (Red Hat family)

With SELinux enforcing, a program in `/opt` started by systemd may be denied. If `journalctl` shows
`Permission denied` at start and `ausearch -m avc -ts recent` lists `rizzserver-service`, label the program folder:

```bash
sudo semanage fcontext -a -t bin_t '/opt/rizzserver(/.*)?'
sudo restorecon -Rv /opt/rizzserver
```

## Install the desktop app

The desktop app is a per-user program; no administrator rights are needed.

```bash
mkdir -p ~/.local/opt/rizzserver
tar -xzf RizzServer-1.0.0-linux-x64.tar.gz -C ~/.local/opt/rizzserver
~/.local/opt/rizzserver/RizzServer
```

To start it from the applications menu, add a launcher:

```bash
mkdir -p ~/.local/share/applications
cat > ~/.local/share/applications/rizzserver.desktop <<DESKTOP
[Desktop Entry]
Type=Application
Name=RizzServer
Comment=OPC UA gateway
Exec=$HOME/.local/opt/rizzserver/RizzServer
Terminal=false
Categories=Development;Network;
DESKTOP
```

The app keeps its project and settings in `~/.config/RizzServer`. Serial ports need your user in the `dialout`
group (`sudo usermod -aG dialout $USER`, then sign out and in again).

> [!TIP]
> For the desktop app to remember API keys, the desktop needs a Secret Service keyring: GNOME Keyring (GNOME,
> Cinnamon, MATE, Xfce) or KWallet (KDE Plasma), with `libsecret-1-0` installed, as on every mainstream desktop. See
> [Where the key is stored](connecting-the-desktop-app.md#where-the-key-is-stored).

## Remove

```bash
sudo systemctl disable --now rizzserver
sudo rm /etc/systemd/system/rizzserver.service
sudo systemctl daemon-reload
sudo rm -rf /opt/rizzserver
# Data and account (only if you no longer need the project, keys and certificates):
sudo userdel rizzserver
sudo rm -rf /var/lib/rizzserver

# Desktop app
rm -rf ~/.local/opt/rizzserver ~/.local/share/applications/rizzserver.desktop
```
