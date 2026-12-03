#!/bin/sh
# Refreshes the place database Umami reads (GeoLite2-City) inside the running counter, from the same
# redistribution Umami's own image build downloads it from. Umami looks a visitor's country and city up in
# the file baked into its image when that image was built and never updates it; this copies a newer one in
# and restarts the counter, which is down for a few seconds (events sent then are lost).
#
# Run from deploy's crontab on the host (see deploy/README.md, "Page counter: the place database"):
#   20 3 * * 2,5 /bin/sh /srv/essenthos/deploy/geo-update.sh >> /srv/essenthos/logs/geo.log 2>&1
#
# The download is checked against the published SHA-256, the file must look like a MaxMind database of a
# plausible size, and nothing is copied when the counter already holds the same file. A container made
# again by a deploy starts with its image's file; the next run copies the newer one back.
#
#   geo-update.sh          download, compare, copy and restart when newer
#   geo-update.sh --dry    download and compare only; copies nothing and restarts nothing
set -eu

ROOT=${ROOT:-/srv/essenthos}
DIR=$ROOT/geo
CONTAINER=${UMAMI_CONTAINER:-essenthos-umami-1}
BASE=${GEO_BASE_URL:-https://raw.githubusercontent.com/GitSquared/node-geolite2-redist/master/redist}
TARGET=/app/geo/GeoLite2-City.mmdb
DRY=no
[ "${1:-}" = "--dry" ] && DRY=yes

say() { echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) geo-update: $*"; }

mkdir -p "$DIR"
work=$(mktemp -d "$DIR/run.XXXXXX")
trap 'rm -rf "$work"' EXIT

curl -fsSL --retry 2 --max-time 600 -o "$work/city.tar.gz" "$BASE/GeoLite2-City.tar.gz"
expected=$(curl -fsSL --retry 2 --max-time 60 "$BASE/GeoLite2-City.tar.gz.sha256" | cut -d' ' -f1)
actual=$(sha256sum "$work/city.tar.gz" | cut -d' ' -f1)
if [ -z "$expected" ] || [ "$expected" != "$actual" ]; then
    say "the download does not match its published SHA-256 (expected '$expected', got '$actual'); nothing changed"
    exit 1
fi

mkdir "$work/x"
tar -xzf "$work/city.tar.gz" -C "$work/x"
mmdb=$(find "$work/x" -name GeoLite2-City.mmdb -type f | head -n 1)
if [ -z "$mmdb" ]; then
    say "the archive holds no GeoLite2-City.mmdb; nothing changed"
    exit 1
fi
size=$(wc -c < "$mmdb")
# The City database is about 50-60 MB; its metadata, at the end, names MaxMind.
if [ "$size" -lt 20000000 ] || ! tail -c 300000 "$mmdb" | grep -q "MaxMind.com"; then
    say "GeoLite2-City.mmdb does not look like the City database ($size bytes); nothing changed"
    exit 1
fi

new=$(sha256sum "$mmdb" | cut -d' ' -f1)
old=$(docker exec "$CONTAINER" sha256sum "$TARGET" 2>/dev/null | cut -d' ' -f1 || true)
if [ "$new" = "$old" ]; then
    say "the counter already holds this database ($size bytes); nothing changed"
    exit 0
fi
if [ "$DRY" = yes ]; then
    say "would copy a new database ($size bytes, $new) over the counter's (${old:-none}) and restart it"
    exit 0
fi

docker cp "$mmdb" "$CONTAINER:$TARGET"
docker restart "$CONTAINER" > /dev/null
i=0
until docker ps --filter "name=^${CONTAINER}\$" --filter status=running --format '{{.Names}}' | grep -q .; do
    i=$((i + 1))
    if [ "$i" -ge 30 ]; then
        say "the counter did not come back after the restart"
        exit 1
    fi
    sleep 2
done
now=$(docker exec "$CONTAINER" sha256sum "$TARGET" | cut -d' ' -f1)
if [ "$now" != "$new" ]; then
    say "the counter runs, but holds $now rather than the new $new"
    exit 1
fi
say "copied a new database ($size bytes, $new; was ${old:-none}) and restarted the counter"
