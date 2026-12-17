# Demo sertifika aracı. Derleme bağlamı: depo kökü
# Örnek: docker run --rm -v ./demo/certs:/certs sahanet-certgen init --out /certs --sites batman,adiyaman
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY tools/SahaNet.CertGen/ tools/SahaNet.CertGen/
RUN dotnet publish tools/SahaNet.CertGen/SahaNet.CertGen.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /out ./
ENTRYPOINT ["dotnet", "SahaNet.CertGen.dll"]
