#!/bin/bash
# Starts the dedicated server from the app version's environment:
#   MODE  a game mode card id: Teams (default), Banner, Domination, RamRoyale
#   MAP   a map scene (default: the server's, Map_IslandV2)
#   PORT  the game port inside the container (default 7777; the app version's "gameport")
#   EXIT_WHEN_EMPTY  seconds with nobody on it before it stops its deployment (default 120)
args=(-batchmode -nographics -server -port "${PORT:-7777}" -mode "${MODE:-Teams}" -exitWhenEmpty "${EXIT_WHEN_EMPTY:-120}" -logFile /dev/stdout)
if [ -n "$MAP" ]; then
    args+=(-map "$MAP")
fi
exec /home/server/game/PlanesServer.x86_64 "${args[@]}"
