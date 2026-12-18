# Versão web (WebAssembly): compila o app e o serve com Kestrel, na porta 8080.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
# O wasm-tools (Emscripten) precisa do Python para ligar as bibliotecas nativas do Skia.
RUN apt-get update && apt-get install -y --no-install-recommends python3 && rm -rf /var/lib/apt/lists/*
RUN dotnet workload install wasm-tools
WORKDIR /repo
COPY Directory.Build.props global.json ./
COPY src/ src/
RUN dotnet publish src/ZabbixMap.Browser -c Release -o /browser
# O servidor gera a própria compressão e o manifesto, então os .br e .gz do passo anterior ficam de fora.
RUN mkdir -p src/ZabbixMap.Web/wwwroot \
    && cp -r /browser/wwwroot/. src/ZabbixMap.Web/wwwroot/ \
    && find src/ZabbixMap.Web/wwwroot \( -name '*.br' -o -name '*.gz' \) -delete \
    && dotnet publish src/ZabbixMap.Web -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ZabbixMap.Web.dll"]
