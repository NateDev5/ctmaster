FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/CTMaster.Web/CTMaster.Web.csproj src/CTMaster.Web/
RUN dotnet restore src/CTMaster.Web/CTMaster.Web.csproj

COPY src/CTMaster.Web/ src/CTMaster.Web/
RUN dotnet publish src/CTMaster.Web/CTMaster.Web.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R $APP_UID /home/app/.aspnet

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CTMaster.Web.dll"]
