# --- 1. Aşama: Derleme (SDK imajı) ---
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce yalnızca .csproj dosyalarını kopyala -> Docker katman önbelleği (cache) sayesinde
# NuGet paketleri değişmedikçe 'dotnet restore' saniyeler yerine 0 sn sürer!
COPY src/FinQueryAgent.Domain/FinQueryAgent.Domain.csproj src/FinQueryAgent.Domain/
COPY src/FinQueryAgent.Application/FinQueryAgent.Application.csproj src/FinQueryAgent.Application/
COPY src/FinQueryAgent.Infrastructure/FinQueryAgent.Infrastructure.csproj src/FinQueryAgent.Infrastructure/
COPY src/FinQueryAgent.Worker/FinQueryAgent.Worker.csproj src/FinQueryAgent.Worker/

RUN dotnet restore src/FinQueryAgent.Worker/FinQueryAgent.Worker.csproj

# Şimdi kaynak kodları kopyala ve Release çıktısını üret
COPY src/ src/

RUN dotnet publish src/FinQueryAgent.Worker/FinQueryAgent.Worker.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# --- 2. Aşama: Çalıştırma (Yalnızca hafif .NET 10 Runtime + tam ICU/tr-TR + tzdata) ---
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .

# Güvenlik: Container'ı root olarak değil, yerleşik yetkisiz 'app' kullanıcısıyla çalıştır
USER app

ENTRYPOINT ["dotnet", "FinQueryAgent.Worker.dll"]