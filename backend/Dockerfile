FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY SubTrack.Api/SubTrack.Api.csproj SubTrack.Api/
RUN dotnet restore SubTrack.Api/SubTrack.Api.csproj
COPY . .
RUN dotnet publish SubTrack.Api/SubTrack.Api.csproj -c Release -o /app --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
RUN mkdir -p /app/certs
ADD --chmod=644 https://truststore.pki.rds.amazonaws.com/global/global-bundle.pem /app/certs/rds-global-bundle.pem
RUN chmod 755 /app/certs
USER $APP_UID
ENTRYPOINT ["dotnet","SubTrack.Api.dll"]
