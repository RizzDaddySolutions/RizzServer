# Headless RizzServer (OPC UA gateway + REST API)
#   docker build -t rizzserver .
#   docker run -d --name rizzserver -p 4840:4840 -p 127.0.0.1:5080:5080 -v rizzserver-data:/data rizzserver
#   docker logs rizzserver   # the first start prints an admin API key once
#   curl -k https://127.0.0.1:5080/health
#   docker exec rizzserver ./rizzserver-service keys create ops Operator   # more keys, with a role

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY RizzServer.Core/ RizzServer.Core/
COPY RizzServer.Sdk/ RizzServer.Sdk/
COPY RizzServer.Drivers/ RizzServer.Drivers/
COPY RizzServer.Server/ RizzServer.Server/
COPY RizzServer.Service/ RizzServer.Service/
RUN dotnet publish RizzServer.Service -c Release -o /app --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# Project, API key and certificates live in the volume.
# Inside a container the API must listen on all interfaces, which the service only allows over HTTPS (a plain-HTTP
# non-loopback address is refused at startup). A self-signed certificate is created in /data on the first start; set
# CertificatePath in /data/service.json to use your own.
ENV RIZZSERVER_DATA_DIR=/data \
    RIZZSERVER_API_URLS=https://0.0.0.0:5080
VOLUME /data
# 5080 = REST API, 4840 = OPC UA (change the port under OPC UA Server settings to publish another one)
EXPOSE 5080 4840

# The API key is generated on first start. Set RIZZSERVER_API_KEY to choose your own.
ENTRYPOINT ["./rizzserver-service"]
