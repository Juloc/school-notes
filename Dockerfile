FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY base/ base/
COPY src/ src/
COPY database/ database/
# The commit comes from the caller (CI); the version stands in Directory.Build.props.
ARG COMMIT=
RUN dotnet publish src/JuNotes.Frontend/JuNotes.Frontend.csproj -c Release -o /app -p:SourceRevisionId=${COMMIT}

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# The Codex program, one fixed version: the archive is checked against a fixed SHA-256 before anything is unpacked, else the build stops (as the AI app's deploy/codex/Dockerfile
# does; version and both sums are replaced together, and CodexImageTests holds them).
ARG CODEX_VERSION=0.171.0
ARG CODEX_SHA256_AMD64=01baa2e47809f8597be5b2f8abd4e4dfe3fb5bcb6e504c2fbaaad97056c15e8d
ARG CODEX_SHA256_ARM64=bcf50b836385e51bd2976ab2bbe92b1b08a1cbe37712eb8dbe378aa78d24871c
ARG TARGETARCH
# pg_dump has to be at least as new as the database, so the client comes from the PostgreSQL project's own repository.
RUN apt-get update \
 && apt-get install -y --no-install-recommends ca-certificates curl \
 && install -d /usr/share/postgresql-common/pgdg \
 && curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
 && . /etc/os-release \
 && echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" > /etc/apt/sources.list.d/pgdg.list \
 && apt-get update \
 && apt-get install -y --no-install-recommends postgresql-client-18 \
 && case "${TARGETARCH:-$(dpkg --print-architecture)}" in \
      amd64) triple=x86_64-unknown-linux-musl; sha="$CODEX_SHA256_AMD64";; \
      arm64) triple=aarch64-unknown-linux-musl; sha="$CODEX_SHA256_ARM64";; \
      *) echo "No Codex for this architecture" >&2; exit 1;; \
    esac \
 && curl -fsSL -o /tmp/codex.tar.gz "https://github.com/openai/codex/releases/download/rust-v${CODEX_VERSION}/codex-${triple}.tar.gz" \
 && echo "${sha}  /tmp/codex.tar.gz" | sha256sum -c - \
 && mkdir /tmp/x && tar -xzf /tmp/codex.tar.gz -C /tmp/x "codex-${triple}" \
 && install -m 0755 "/tmp/x/codex-${triple}" /usr/local/bin/codex \
 && rm -rf /tmp/codex.tar.gz /tmp/x \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /data/backups /data/assets /data/codex /data/base && chown -R app:app /data

ENV ASPNETCORE_URLS=http://+:8080 \
    Backup__Directory=/data/backups \
    Assets__Directory=/data/assets \
    Codex__Home=/data/codex \
    BASE_DATA=/data/base \
    Backup__PgDump=/usr/lib/postgresql/18/bin/pg_dump
WORKDIR /app
COPY --from=build /app .
USER app
VOLUME /data
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "JuNotes.Frontend.dll"]
