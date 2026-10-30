# The Winging It dedicated server, as Edgegap runs it. Build context: the project's Builds/ folder, after
# PlayerBuilder.BuildLinuxServer() has made Builds/LinuxServer/ (deploy-edgegap.ps1 does both).
FROM ubuntu:22.04

ARG DEBIAN_FRONTEND=noninteractive
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates \
    && rm -rf /var/lib/apt/lists/*

RUN useradd --create-home server
COPY --chown=server LinuxServer/ /home/server/game/
COPY --chown=server boot.sh /home/server/boot.sh
RUN chmod +x /home/server/game/PlanesServer.x86_64 /home/server/boot.sh

USER server
WORKDIR /home/server
CMD ["/home/server/boot.sh"]
