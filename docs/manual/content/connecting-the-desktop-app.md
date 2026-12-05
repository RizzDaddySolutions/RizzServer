# Connecting the desktop app to a headless service

The desktop app can open the project of a headless service, on the same computer or across the network, and work
on it as if it were local: edit channels, devices and tags, start and stop the runtime, watch live values in the
Quick Client and read the service's event log. The service keeps running when the app disconnects or closes.

**The API key is entered once.** After the first successful connection the app keeps the key in the operating
system's secure credential store, and fills it in by itself the next time you connect to the same address.

## Before you connect

You need:

- The **service address**: `http://127.0.0.1:5080` on the same computer or through an SSH tunnel,
  `https://<host>:5080` with the built-in HTTPS, or `https://<proxy name>` behind a reverse proxy (see
  [Exposing the API on the network](service-configuration.md#exposing-the-api-on-the-network)).
- An **API key** with the **Admin** role, printed when the service was installed or created with `keys create`
  (see [API keys](service-configuration.md#api-keys)).
- The desktop app's own runtime **stopped** (**Stop Runtime** in the toolbar).

## Connect for the first time

1. Choose **File ▸ Connect to Service…**.
2. Type the **Service address**. A scheme is optional: `gateway01:5080` means `http://gateway01:5080`.
3. Paste the **API key**.
4. Leave **Remember the key on this computer** ticked. The text beside it names the store the key goes to.
5. Choose **Connect**.

The project tree now shows the service's project, and the status bar reads `Remote: <address>`. After a successful
connection the key is saved for that address; the event log notes *Saved the API key for … in …*.

## Connect again

Choose **File ▸ Connect to Service…**. The last address is filled in and, below the key box, the window says
*A key for this address is saved in …*. Leave the key box empty and choose **Connect** (or press **Enter**). Nothing
needs to be typed.

The saved key belongs to the address, so each service you manage keeps its own key. Typing another address shows
whether a key is saved for it as soon as you leave the address box.

## Change or remove the saved key

| To | Do this in **Connect to Service** |
|---|---|
| Replace the key (it was revoked or you were given a new one) | Type the new key and connect. On success it replaces the saved one. |
| Remove the key | Choose **Forget saved key**. |
| Connect without keeping the key | Clear **Remember the key on this computer** before connecting. A key already saved for that address is removed once the connection succeeds. |

When a saved key no longer works (for example after `keys revoke`), the window says
*The service rejected the saved API key …*. Type the current key; it replaces the saved one.

## Where the key is stored

The key is never written to `ui-settings.json`, the project, or any other file of RizzServer. It goes to the
credential store of the operating system, under the signed-in user, one entry per service address:

| Platform | Store | Entry | Protection |
|---|---|---|---|
| Windows | **Credential Manager** (Windows Credentials) | Generic credential `RizzServer:<address>` | Encrypted with DPAPI for your Windows account |
| macOS | **Keychain** (login keychain) | Password item, service `RizzServer`, account `<address>` | Encrypted by the Keychain; macOS asks before an app it does not recognise reads it |
| Linux | **Secret Service** keyring: GNOME Keyring, KWallet, KeePassXC | Item *RizzServer API key (&lt;address&gt;)*, attributes `service=RizzServer`, `account=<address>` | Encrypted in your keyring, unlocked at sign-in |

`<address>` is the service address in lower case without a trailing slash, for example
`https://gateway01.example.com:5080`.

### Look at or remove saved keys outside the app

**Windows** (Command Prompt or PowerShell):

```powershell
cmdkey /list:RizzServer*
cmdkey /delete:RizzServer:https://gateway01.example.com:5080
```

or **Control Panel ▸ Credential Manager ▸ Windows Credentials**.

**macOS**:

```bash
security find-generic-password -s RizzServer -a https://gateway01.example.com:5080
security delete-generic-password -s RizzServer -a https://gateway01.example.com:5080
```

or the **Keychain Access** app (search for *RizzServer*).

**Linux** (`secret-tool` is in the `libsecret-tools` package):

```bash
secret-tool search --all service RizzServer
secret-tool clear service RizzServer account https://gateway01.example.com:5080
```

or **Passwords and Keys** (Seahorse) on GNOME, **KWalletManager** on KDE.

### When no secure store is available

On a Linux desktop without a Secret Service (for example a minimal window manager without GNOME Keyring or KWallet,
or a session without D-Bus), the app finds no secure place for the key. **Remember the key on this computer** is then
greyed out and the key is asked for at each connection; it is never kept in plain text instead. To enable saving,
install a keyring and sign in again:

```bash
sudo apt install -y gnome-keyring libsecret-1-0      # Debian, Ubuntu
sudo dnf install -y gnome-keyring libsecret          # Red Hat, Fedora
```

If the keyring exists but saving fails (a locked keyring that was not unlocked, for example), the connection still
succeeds and the event log explains why the key was not saved.

> [!WARNING]
> A saved key can be used by anyone who can sign in as you on that computer. Lock your session when you leave, give
> each engineer a key of their own (`keys create engineering-<name> Admin`), and revoke the key of a lost or
> retired computer on the service with `keys revoke <name>`.

## Working on a remote project

- **Editing.** You edit a copy of the service's project. **Save (Ctrl+S)** sends it to the service, which validates
  it and either applies it or lists the problems. The status bar shows `● unsaved changes` while your copy differs.
- **Runtime.** **Start Runtime** and **Stop Runtime** control the service. Editing is locked while it runs, as for a
  local project; a start or stop made by someone else shows within a second or two.
- **Live data.** The project tree's status dots, the Quick Client and the event log show the service's state. Writes
  from the Quick Client go through the service to the device.
- **Disconnect.** **File ▸ Disconnect** returns to your local project. The service keeps running.
- **Connection lost.** If the service becomes unreachable the status bar says so, and the app reconnects by itself
  with the key it holds.
- **Limits.** Serial ports of the remote computer cannot be listed (type the port name in the wizard), live serial
  capture in the Protocol Designer is not available, and OPC UA users are managed on the service.

## Trusting a self-signed certificate

With the built-in HTTPS (see [Exposing the API on the network](service-configuration.md#b-built-in-https)), the
service uses a self-signed certificate that the engineering computer does not trust yet, and the connection fails
with a certificate error. Trust it once on each engineering computer.

**1. Get the certificate.** From the engineering computer (OpenSSL is included in macOS and Linux, and in Git for
Windows):

```bash
openssl s_client -connect gateway01:5080 -servername gateway01 </dev/null 2>/dev/null | openssl x509 -out gateway01.crt
openssl x509 -in gateway01.crt -noout -subject -fingerprint -sha256
```

**2. Check that it is really the server's.** On the server, print the fingerprint of its certificate and compare the
two:

```bash
sudo openssl pkcs12 -in /var/lib/rizzserver/service-cert.pfx -nokeys -passin pass: | openssl x509 -noout -fingerprint -sha256
```

```powershell
# Windows server
$c = [System.Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile('C:\ProgramData\RizzServer\service-cert.pfx', '')
$c.GetCertHashString('SHA256')
```

**3. Trust it** on the engineering computer:

```powershell
# Windows (current user; no administrator rights needed)
Import-Certificate -FilePath .\gateway01.crt -CertStoreLocation Cert:\CurrentUser\Root
```

```bash
# macOS
sudo security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain gateway01.crt

# Debian, Ubuntu
sudo cp gateway01.crt /usr/local/share/ca-certificates/rizzserver-gateway01.crt
sudo update-ca-certificates

# Red Hat, Rocky, AlmaLinux, Fedora
sudo cp gateway01.crt /etc/pki/ca-trust/source/anchors/rizzserver-gateway01.crt
sudo update-ca-trust
```

**4. Connect with the host name** in the certificate (`https://gateway01:5080`). The certificate names `localhost`,
`127.0.0.1` and the server's host name; an IP address or another name does not match. Add the name to DNS or to the
engineering computer's hosts file if it does not resolve.
