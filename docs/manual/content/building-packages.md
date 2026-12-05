# Building the packages

RizzServer is distributed as source code. You build the packages once per version, on any one computer, and copy
them to the computers you install on. .NET publishes for every platform from every platform, so a single Windows,
Linux or Mac build machine can produce all of them, with one exception: the Windows MSI is built on Windows.

## Prepare the build computer

You need Git, the .NET 10 SDK and, for the scripts in `installer/`, PowerShell 7.

**Windows** (PowerShell):

```powershell
winget install --id Git.Git -e
winget install --id Microsoft.DotNet.SDK.10 -e
winget install --id Microsoft.PowerShell -e
```

**Ubuntu and Debian**:

```bash
sudo apt update
sudo apt install -y git dotnet-sdk-10.0
```

On Debian, and on Ubuntu releases whose own archive does not carry .NET 10, add Microsoft's package repository first
(see *Install .NET on Linux* in Microsoft's documentation), then run the same `apt install`.

**Red Hat Enterprise Linux, Rocky, AlmaLinux, Fedora**:

```bash
sudo dnf install -y git dotnet-sdk-10.0
```

**macOS** (with [Homebrew](https://brew.sh)):

```bash
brew install git
brew install --cask dotnet-sdk
brew install --cask powershell      # only for the installer/ scripts
```

Check the SDK:

```bash
dotnet --list-sdks          # a 10.0.x line must be listed
```

## Get the source

```bash
git clone https://github.com/RizzDaddySolutions/RizzServer.git
cd RizzServer
git checkout <tag-or-branch>        # optional: the version you want to build
```

The version written into the packages comes from `Directory.Build.props` (`<Version>`); every command below can
override it.

## Build with the scripts (PowerShell 7, any OS)

```powershell
# Desktop app, portable archives for every platform (artifacts/portable/)
./installer/publish-portable.ps1

# Headless service, portable archives for every platform
./installer/publish-portable.ps1 -Component Service

# Only some platforms, with an explicit version
./installer/publish-portable.ps1 -Component Service -Runtimes linux-x64,linux-arm64 -Version 1.2.0

# Windows MSI of the desktop app (Windows only; artifacts/installer/)
./installer/build.ps1
./installer/build.ps1 -Version 1.2.0
```

## Build with plain `dotnet` commands (bash, no PowerShell)

The scripts are thin wrappers around `dotnet publish`. On Linux and macOS you can run the same steps directly:

```bash
VERSION=1.0.0
OUT=artifacts/portable
mkdir -p "$OUT"

# Headless service
for RID in linux-x64 linux-arm64 osx-arm64 osx-x64; do
  dotnet publish RizzServer.Service -c Release -r "$RID" --self-contained true \
    -p:Version="$VERSION" -p:DebugType=None -p:DebugSymbols=false \
    -o "$OUT/RizzServer.Service-$VERSION-$RID"
  tar -czf "$OUT/RizzServer.Service-$VERSION-$RID.tar.gz" -C "$OUT/RizzServer.Service-$VERSION-$RID" .
done

# Desktop app
for RID in linux-x64 linux-arm64 osx-arm64 osx-x64; do
  dotnet publish RizzServer.App -c Release -r "$RID" --self-contained true \
    -p:Version="$VERSION" -p:DebugType=None -p:DebugSymbols=false \
    -o "$OUT/RizzServer-$VERSION-$RID"
  tar -czf "$OUT/RizzServer-$VERSION-$RID.tar.gz" -C "$OUT/RizzServer-$VERSION-$RID" .
done
```

> [!TIP]
> Use `tar` rather than `zip` for Linux and macOS packages: `tar` keeps the executable permission of
> `rizzserver-service` and `RizzServer`. The scripts do the same.

## What you get

| File | Contents |
|---|---|
| `artifacts/installer/RizzServer-<version>-x64.msi` | Windows installer of the desktop app |
| `artifacts/portable/RizzServer-<version>-<rid>.zip` or `.tar.gz` | Desktop app (`RizzServer.exe` or `RizzServer`) |
| `artifacts/portable/RizzServer.Service-<version>-<rid>.zip` or `.tar.gz` | Headless service (`rizzserver-service.exe` or `rizzserver-service`) |

A service package is about 120 MB unpacked; the desktop app about 150 MB.

## Run from source (development)

For a quick try, no package is needed:

```bash
dotnet run --project RizzServer.App          # desktop app
dotnet run --project RizzServer.Service      # headless service; the first run prints an admin API key
```

Set `RIZZSERVER_DATA_DIR` to a scratch folder when you experiment, so that a test project does not overwrite your
real one (see [Ports, paths and files](ports-and-paths.md)).
