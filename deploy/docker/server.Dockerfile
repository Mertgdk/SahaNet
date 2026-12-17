# SahaNet sunucusu. Derleme bağlamı: depo kökü (docker build -f deploy/docker/server.Dockerfile .)

# 1) Panel (Vite + React)
FROM node:22-alpine AS panel
WORKDIR /panel
COPY panel/package.json panel/package-lock.json ./
RUN npm ci
COPY panel/ ./
RUN npm run build

# 2) Sunucu
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/SahaNet.Core/SahaNet.Core.csproj src/SahaNet.Core/
COPY src/SahaNet.Server/SahaNet.Server.csproj src/SahaNet.Server/
RUN dotnet restore src/SahaNet.Server/SahaNet.Server.csproj
COPY src/SahaNet.Core/ src/SahaNet.Core/
COPY src/SahaNet.Server/ src/SahaNet.Server/
RUN dotnet publish src/SahaNet.Server/SahaNet.Server.csproj -c Release --no-restore -o /out

# 3) Çalışma imajı
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /out ./
COPY --from=panel /panel/dist ./wwwroot
# Kestrel uç noktaları uygulama yapılandırmasından (SahaNet:PanelPort / AgentPort) gelir
ENV ASPNETCORE_URLS=
ENV ASPNETCORE_HTTP_PORTS=
EXPOSE 8080 8443
# Bilerek root: kenar ping'i (System.Net.Ping) Linux'ta ham ICMP soketi ister. Root olmayan "app" kullanıcısı denendi:
# "The system's ping utility could not be found" hatasıyla ping başarısız oldu (imajda ping aracı yok, CAP_NET_RAW yok).
# Root, Docker varsayılanındaki NET_RAW yetkisiyle çalışır. Demo kapsamında kabul edildi.
USER root
ENTRYPOINT ["dotnet", "SahaNet.Server.dll"]
