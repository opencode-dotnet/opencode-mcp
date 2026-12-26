# One image: opencode-mcp, the OpenCode that its tests use, and Git. Build it from the root of the repository:
#   docker build -t opencode-mcp -f packaging/container/Dockerfile .
# packages.yml gives it the server that is already built and tested, and the first stage does not run: --build-context server=<folder>

FROM mcr.microsoft.com/dotnet/sdk:11.0.101-azurelinux3.0-aot AS build
WORKDIR /source
COPY . .
# There is no Git history here for SourceLink, and CI has run the analyzers.
RUN dotnet publish src/OpenCode.Mcp/OpenCode.Mcp.csproj -c Release -o /server -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -p:RunAnalyzers=false \
    && mv /server/OpenCode.Mcp /server/opencode-mcp && rm -f /server/*.dbg

FROM scratch AS server
COPY --from=build /server /

FROM node:24-slim AS opencode
COPY tools/opencode/package.json tools/opencode/package-lock.json ./
# As in OpenCode's own image: on x64 the program that also runs without AVX2, which some virtual servers do not have.
RUN npm ci --ignore-scripts --no-audit --no-fund \
    && mv "node_modules/@opencode/cli-linux-$(node -p 'process.arch === "x64" ? "x64-baseline" : process.arch')" /opencode

FROM debian:13-slim@sha256:faa19aad47c2bab02ff384beff2e98af8a452d6a089015a639b502e123d48979
# Git on Windows writes files with Windows line endings. With "input" Git takes them out at a commit, as Git on Windows does, and never adds any.
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates git tini \
    && rm -rf /var/lib/apt/lists/* && git config --system safe.directory '*' && git config --system core.autocrlf input && mkdir /data /projects /etc/opencode
COPY --from=opencode /opencode /opt/opencode
COPY --from=server / /opt/opencode-mcp
COPY LICENSE THIRD-PARTY-NOTICES.md /opt/opencode-mcp/
COPY packaging/container/LICENSE-opencode /opt/opencode/LICENSE
COPY --chmod=755 packaging/container/opencode packaging/container/start /usr/local/bin/
ENV HOME=/data OPENCODE_DISABLE_AUTOUPDATE=1
WORKDIR /projects
VOLUME /data
EXPOSE 8080
HEALTHCHECK --start-period=30s CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 4<>/dev/tcp/127.0.0.1/4096"]
LABEL org.opencontainers.image.source=https://github.com/opencode-dotnet/opencode-mcp org.opencontainers.image.licenses=MIT
ENTRYPOINT ["tini", "--", "start"]
