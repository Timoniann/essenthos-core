FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
# Where the smaller copies of the pictures are kept, since the pictures themselves are mounted
# read-only. Owned by the user the API runs as, so an empty volume mounted over it is writable too.
RUN mkdir /image-cache && chown $APP_UID /image-cache
ENV Images__CachePath=/image-cache
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
# Only the API and what it references. Essenthos.Forge is deliberately absent: the loaders, both
# SIL.Machine packages and every parser stay off the image a server runs, and the compiler enforces
# that the API never needed them.
COPY ["Essenthos.Api/Essenthos.Api.csproj", "Essenthos.Api/"]
COPY ["Essenthos.Corpus/Essenthos.Corpus.csproj", "Essenthos.Corpus/"]
COPY ["Essenthos.Accounts/Essenthos.Accounts.csproj", "Essenthos.Accounts/"]
COPY ["Essenthos.Answers/Essenthos.Answers.csproj", "Essenthos.Answers/"]
RUN dotnet restore "Essenthos.Api/Essenthos.Api.csproj"
COPY Essenthos.Api/ Essenthos.Api/
COPY Essenthos.Corpus/ Essenthos.Corpus/
COPY Essenthos.Accounts/ Essenthos.Accounts/
COPY Essenthos.Answers/ Essenthos.Answers/
WORKDIR "/src/Essenthos.Api"
RUN dotnet build "Essenthos.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
# The commit this image is built from. The build context carries no .git, so the SDK cannot find it
# itself; given here, it ends up after the + of the informational version, which /v1/health/version
# reports so whoever deploys can tell what an environment runs.
ARG SOURCE_COMMIT=
# For the image's own architecture only (BuildKit sets TARGETARCH): without it the native libraries of
# every platform SkiaSharp and the rest ship for are published too, Windows' among them, which was
# 470 of the image's 530 MB of application.
ARG TARGETARCH
RUN dotnet publish "Essenthos.Api.csproj" -c $BUILD_CONFIGURATION -a $TARGETARCH --self-contained false -o /app/publish /p:UseAppHost=false ${SOURCE_COMMIT:+/p:SourceRevisionId=$SOURCE_COMMIT}

FROM base AS final
# The healthcheck's probe: the runtime image ships neither curl nor wget, and the readiness
# endpoint is what compose's healthcheck asks for.
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Essenthos.Api.dll"]
