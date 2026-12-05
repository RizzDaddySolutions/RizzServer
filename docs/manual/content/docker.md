# Installing with Docker

The container image runs the headless service. It suits quick evaluations and container hosts, and is the easiest
way to run RizzServer on Linux distributions that the portable packages do not cover. The commands work the same
with Docker Engine on Linux, Docker Desktop on Windows and macOS, and Podman (`podman` in place of `docker`).

## Build the image

From a checkout of the repository (see [Building the packages](building-packages.md#get-the-source)):

```bash
docker build -t rizzserver:1.0.0 -t rizzserver:latest .
```

The build compiles the service inside an SDK container and copies it into the slim ASP.NET runtime image, so the
host needs nothing but Docker. Build on an Arm64 host (or with `docker buildx build --platform linux/arm64`) for Arm
targets.

## Run it

### With Docker Compose (recommended)

```bash
docker compose -f deploy/docker-compose.yml up -d
docker compose -f deploy/docker-compose.yml logs rizzserver | grep -A1 "First run"
```

The Compose file publishes OPC UA on port 4840 of every interface, the REST API on `127.0.0.1:5080` only, keeps the
data in the named volume `rizzserver-data`, and restarts the container unless you stop it.

### With `docker run`

```bash
docker volume create rizzserver-data
docker run -d --name rizzserver --restart unless-stopped \
  -p 4840:4840 -p 127.0.0.1:5080:5080 \
  -v rizzserver-data:/data \
  rizzserver:latest
docker logs rizzserver
```

The first start prints the admin API key:

```text
First run: created an admin API key. Save it now, it cannot be shown again:
  3q2-7Yb0…
```

> [!TIP]
> To choose the key yourself instead, start the container with `-e RIZZSERVER_API_KEY=<a long random string>` (for
> example from `openssl rand -base64 32`). That key is an admin key that is never written to disk.

## HTTPS inside the container

Inside a container the API has to listen on all interfaces (`0.0.0.0`), and the service refuses to do that over plain
HTTP, because the API key would cross the network in clear text. The image therefore listens on
**`https://0.0.0.0:5080`** and creates a self-signed certificate in the volume (`/data/service-cert.pfx`) on its first
start.

```bash
curl -k https://127.0.0.1:5080/health
```

`-k` tells curl to accept the self-signed certificate. The desktop app asks you to trust it the first time it
connects (see [Trusting a self-signed certificate](connecting-the-desktop-app.md#trusting-a-self-signed-certificate));
for many users, put a reverse proxy with a real certificate in front instead (see
[Exposing the API on the network](service-configuration.md#exposing-the-api-on-the-network)). To use your own
certificate, copy the PFX into the volume and set `CertificatePath` and `CertificatePassword` in `/data/service.json`.

## Manage keys and the project

The service's command-line tools run inside the container, on the volume's data:

```bash
docker exec rizzserver ./rizzserver-service keys list
docker exec rizzserver ./rizzserver-service keys create engineering Admin
docker exec rizzserver ./rizzserver-service keys create grafana Viewer
docker exec rizzserver ./rizzserver-service security-report
docker cp rizzserver:/data/config.json ./config-backup.json
```

## Serial devices

Map each serial adapter into the container and give it the host's device name:

```yaml
services:
  rizzserver:
    devices:
      - /dev/ttyUSB0:/dev/ttyUSB0
```

or `--device /dev/ttyUSB0:/dev/ttyUSB0` with `docker run`. Serial devices can be mapped only on Linux hosts.

## Update

```bash
git pull
docker build -t rizzserver:latest .
docker compose -f deploy/docker-compose.yml up -d        # recreates the container; the volume keeps the data
```
