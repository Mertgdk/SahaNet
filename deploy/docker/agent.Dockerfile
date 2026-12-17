# Bağlam: depo kökü (docker build -f deploy/docker/agent.Dockerfile .)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce yalnız proje dosyaları: restore katmanı önbelleğe alınır
COPY global.json Directory.Build.props ./
COPY src/SahaNet.Core/SahaNet.Core.csproj src/SahaNet.Core/
COPY src/SahaNet.Agent/SahaNet.Agent.csproj src/SahaNet.Agent/
RUN dotnet restore src/SahaNet.Agent/SahaNet.Agent.csproj

COPY src/SahaNet.Core/ src/SahaNet.Core/
COPY src/SahaNet.Agent/ src/SahaNet.Agent/
# Yerelden gelen obj/bin klasörleri (Windows yolları) atılır; paketler önceki restore katmanından gelir
RUN rm -rf src/SahaNet.Core/obj src/SahaNet.Core/bin src/SahaNet.Agent/obj src/SahaNet.Agent/bin \
    && dotnet publish src/SahaNet.Agent/SahaNet.Agent.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
# iproute2: demo ağ betiği rota ekler (NET_ADMIN gerekir)
RUN apt-get update \
    && apt-get install -y --no-install-recommends iproute2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
COPY deploy/docker/agent-net-entrypoint.sh /usr/local/bin/agent-net-entrypoint.sh
RUN chmod +x /usr/local/bin/agent-net-entrypoint.sh

# Ham ICMP ve rota için root gerekir (NET_ADMIN, NET_RAW ile çalıştırılır)
USER root
ENV SAHANET_AGENT_CONFIG=/config/agent.json
ENTRYPOINT ["/usr/local/bin/agent-net-entrypoint.sh"]
CMD ["dotnet", "SahaNet.Agent.dll"]
