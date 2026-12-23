FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Backend/Backend.csproj Backend/
COPY Frontend/Frontend.csproj Frontend/
COPY Shared/Shared.csproj Shared/
RUN dotnet restore Backend/Backend.csproj

COPY Backend/ Backend/
COPY Frontend/ Frontend/
COPY Shared/ Shared/
RUN dotnet publish Backend/Backend.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Backend.dll"]
