FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY src/Psp.Domain/Psp.Domain.csproj src/Psp.Domain/
COPY src/Psp.Plugins.Abstractions/Psp.Plugins.Abstractions.csproj src/Psp.Plugins.Abstractions/
COPY src/Psp.BankIntegration/Psp.BankIntegration.csproj src/Psp.BankIntegration/
COPY src/Psp.Plugins.Card/Psp.Plugins.Card.csproj src/Psp.Plugins.Card/
COPY src/Psp.Plugins.Qr/Psp.Plugins.Qr.csproj src/Psp.Plugins.Qr/
COPY src/Psp.Api/Psp.Api.csproj src/Psp.Api/
RUN dotnet restore src/Psp.Api/Psp.Api.csproj
COPY src/ src/
RUN dotnet publish src/Psp.Api/Psp.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Psp.Api.dll"]
