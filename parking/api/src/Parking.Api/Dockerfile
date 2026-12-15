FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY src/Parking.Domain/Parking.Domain.csproj src/Parking.Domain/
COPY src/Parking.Api/Parking.Api.csproj src/Parking.Api/
RUN dotnet restore src/Parking.Api/Parking.Api.csproj
COPY src/ src/
RUN dotnet publish src/Parking.Api/Parking.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Parking.Api.dll"]
