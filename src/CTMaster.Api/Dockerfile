FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/CTMaster.Api/CTMaster.Api.csproj src/CTMaster.Api/
RUN dotnet restore src/CTMaster.Api/CTMaster.Api.csproj

COPY src/CTMaster.Api/ src/CTMaster.Api/
RUN dotnet publish src/CTMaster.Api/CTMaster.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CTMaster.Api.dll"]
