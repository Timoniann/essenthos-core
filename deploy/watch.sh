#!/bin/sh
# Tells the owner in Telegram when production needs him (TSK-1282), and once a day how yesterday went
# (TSK-2167).
#
# It runs on the host as deploy, from deploy's crontab, every five minutes:
#   */5 * * * * /bin/sh /srv/essenthos/deploy/watch.sh >> /srv/essenthos/logs/watch.log 2>&1
# The host rather than a container, because it needs docker (which containers run, the API's log),
# the disk of the volume and of the system, and curl; none of our images has all of them.
#
# What it watches:
#   site       the home page and /v1/health/ready, through the proxy on this machine
#   container  each of the services that should run is up and not unhealthy
#   disk       / and /srv/essenthos under 85%
#   backup     a dump of the readers' accounts written in the last 26 hours
#   api-5xx    ten or more server errors from the API in ten minutes, with the routes behind them
#   browser    readers' browsers reporting crashes (3+ visitors) or failed API calls (30+) in an hour,
#              bots left out, with up to three examples
#   tls        the certificate valid for 14 days more (Caddy renews it at 30)
# A problem is told once it is seen on two runs in a row, again every six hours while it lasts,
# and once more when it is gone. While /srv/essenthos/maintenance/on exists the site checks rest.
#
# Every day at 7:00 UTC it sends a digest of the day before: readers and robots, readers' top pages,
# new accounts and sign-ins, AI search questions and spend, crashes, the API's errors and slowest
# routes, disks, the release served, the backup's age and the certificate. Counts and page names only:
# no address, no e-mail, nothing a reader wrote.
#
# Readers and robots, for the browser alerts and the digest: umami-label.sh (every ten minutes) writes on
# each session `traffic` = person, robot or no-exit (deploy/README.md, "Which sessions are readers").
# The digest counts and lists readers by it: the day before is wholly labelled by 7:00. A browser event
# is a bot's when its session is labelled robot, its `bot` is "yes" (bundles from TSK-2167 on send it),
# or its session has a single page view from Linux, 1920x1080, en-US (a scraper fleet seen before the
# labels; the label catches it too once the session is judged).
#
# The API's log keeps about two hours under load (DOCKER_LOG_MAX_SIZE x MAX_FILE), so each run adds what
# was logged since the run before to $STATE/api/<day>: requests, server errors and time per route, which
# the digest sums. Three days are kept.
#
# Telegram: TELEGRAM_BOT_TOKEN and TELEGRAM_CHAT_ID in the .env beside this file. Neither is ever
# printed: the token goes to curl on its standard input, never on its command line.
#   watch.sh --hello         finds the group the bot was added to, writes its TELEGRAM_CHAT_ID, says hello
#   watch.sh --dry           checks and prints what it would send now; sends nothing, writes no state
#   watch.sh --digest        sends the digest of yesterday now; writes no state
#   watch.sh --dry --digest  prints that digest instead

set -u
DIR=$(cd "$(dirname "$0")" && pwd)
ENV_FILE=${WATCH_ENV_FILE:-$DIR/.env} # another path only to try a copy of this script elsewhere
DATA=/srv/essenthos
STATE="$DATA/watch"
SITE=https://essenthos.org
DRY=
DIGEST=
HELLO=
for arg in "$@"; do
  case "$arg" in
    --dry) DRY=1 ;;
    --digest) DIGEST=1 ;;
    --hello) HELLO=1 ;;
    *) echo "usage: watch.sh [--dry] [--digest] | --hello" >&2; exit 2 ;;
  esac
done
# Where a database's complaints go: the screen on a dry run, nowhere on the five-minute one, where a
# counter that is off would fill the log.
ERRORS=/dev/null
[ -z "$DRY" ] || ERRORS=/dev/stderr
# Lines inside one message are joined by this character, since the list of problems is one per line.
US=$(printf '\037')

env_value() { sed -n "s/^$1=//p" "$ENV_FILE" 2>/dev/null | tail -n 1 | sed 's/^"\(.*\)"$/\1/'; }
TOKEN=$(env_value TELEGRAM_BOT_TOKEN)
CHAT=$(env_value TELEGRAM_CHAT_ID)

telegram() { # method, then curl data arguments
  method=$1
  shift
  printf 'url = "https://api.telegram.org/bot%s/%s"\n' "$TOKEN" "$method" | curl -sS -m 20 -K - "$@"
}

say() {
  text=$(printf '%s' "$1" | tr "$US" '\n')
  if [ -n "$DRY" ]; then
    printf 'would send:\n%s\n\n' "$text"
    return
  fi
  if [ -z "$TOKEN" ] || [ -z "$CHAT" ]; then
    printf '%s no Telegram set, not sent: %s\n' "$(date -u +%FT%TZ)" "$text"
    return
  fi
  telegram sendMessage -o /dev/null --data-urlencode "chat_id=$CHAT" --data-urlencode "text=$text" \
    || printf '%s Telegram did not take: %s\n' "$(date -u +%FT%TZ)" "$text"
}

sql() { # database, then statements; prints the rows, one line each, read-only; nothing where it fails
  printf '%s\n' "set default_transaction_read_only = on; set statement_timeout = '20s'; $2" \
    | docker exec -i essenthos-db-1 sh -c "psql -qAt -v ON_ERROR_STOP=1 -U \"\$POSTGRES_USER\" -d $1" 2>"$ERRORS"
}

lines() { printf '%s\n' "$1" | sed '/^$/d' | sed "s/^/  /" | tr '\n' "$US" | sed "s/$US\$//"; } # rows as message lines

# What readers' browsers reported, as the CTE `tagged`: one row per event of the name given, in the
# window given (a condition on e.created_at), with what it carries and whether it came from a bot.
browser_events() {
  cat <<EOF
with ev as (
  select e.event_id, e.session_id, e.created_at,
    max(d.string_value) filter (where d.data_key = 'bot') as bot,
    max(d.string_value) filter (where d.data_key = 'route') as route,
    max(d.string_value) filter (where d.data_key = 'browser') as browser,
    max(d.string_value) filter (where d.data_key = 'message') as message,
    max(d.string_value) filter (where d.data_key = 'error') as error,
    max(d.string_value) filter (where d.data_key = 'api') as api,
    max(coalesce(round(d.number_value)::text, d.string_value)) filter (where d.data_key = 'status') as status
  from website_event e left join event_data d on d.website_event_id = e.event_id
  where e.event_name = '$1' and $2
  group by e.event_id, e.session_id, e.created_at
), tagged as (
  select ev.*, coalesce(ev.browser, s.browser, '?') as shown_browser,
    left(regexp_replace(coalesce(ev.message, ev.error, ''), '[[:cntrl:]]+', ' ', 'g'), 120) as shown_message,
    coalesce(ev.bot = 'yes', false)
      or exists (select 1 from session_data t where t.session_id = ev.session_id and t.data_key = 'traffic'
        and t.string_value = 'robot')
      or coalesce(s.os = 'Linux' and s.screen = '1920x1080' and s.language = 'en-US'
        and (select count(*) from website_event p where p.session_id = ev.session_id and p.event_type = 1) <= 1,
        false) as is_bot
  from ev join session s on s.session_id = ev.session_id
)
EOF
}

# The number of readers (crashes: visitors; failed calls: events), then up to three examples.
browser_alert() { # event name
  if [ "$1" = crash ]; then
    counted="count(distinct session_id)"
    example="concat_ws(' · ', coalesce(route, '?'), shown_browser, nullif(shown_message, ''))"
  else
    counted="count(*)"
    example="concat_ws(' · ', concat_ws(' ', coalesce(api, '?'), status), 'on ' || coalesce(route, '?'), shown_browser, nullif(shown_message, ''))"
  fi
  sql essenthos_umami "$(browser_events "$1" "e.created_at > now() - interval '1 hour'")
select line from (
  select 0 as o, now() as t, $counted::text as line from tagged where not is_bot
  union all
  (select 1, max(created_at), x from (select created_at, $example as x from tagged where not is_bot) y
   group by x order by 2 desc limit 3)
) z order by o, t desc;"
}

if [ -n "$HELLO" ]; then
  [ -n "$TOKEN" ] || { echo "Put TELEGRAM_BOT_TOKEN=<token> into $ENV_FILE first."; exit 1; }
  if [ -z "$CHAT" ]; then
    CHAT=$(telegram getUpdates | grep -o '"chat":{"id":-[0-9]*' | tail -n 1 | sed 's/.*://')
    if [ -z "$CHAT" ]; then
      echo "No group seen yet. Add the bot to the group, write /start in it, and run this again."
      exit 1
    fi
    printf '\nTELEGRAM_CHAT_ID=%s\n' "$CHAT" >> "$ENV_FILE"
    echo "Found the group and wrote TELEGRAM_CHAT_ID into .env."
  fi
  say "👋 Essenthos watcher here. I write when the site, a backup, the disk or errors need you, and every morning at 7:00 UTC with how yesterday went."
  exit 0
fi

problems=""
problem() { problems="$problems$1|$2|$3
"; } # key, level (red or warn), message

# The site, unless it is closed for an update on purpose.
if [ ! -e "$DATA/maintenance/on" ]; then
  for path in / /v1/health/ready; do
    code=$(curl -s -o /dev/null -m 15 -w '%{http_code}' --resolve essenthos.org:443:127.0.0.1 "$SITE$path")
    [ "$code" = "200" ] || problem "site$(echo "$path" | tr '/' '-')" red "Site down: $path answers $code."
  done
fi

# The services that should run, by what docker says of them. backup-offsite only where the offsite
# profile put a container on the machine: where none was ever created the service is off on
# purpose, and a missing one is not a problem.
services="api web proxy db backup housekeeping umami"
docker ps -a --filter name=essenthos-backup-offsite-1 --format '{{.Names}}' | grep -q . && services="$services backup-offsite"
running=$(docker ps -a --filter name=essenthos- --format '{{.Names}} {{.Status}}')
for service in $services; do
  line=$(printf '%s\n' "$running" | grep "^essenthos-$service-1 " || true)
  case "$line" in
    "") problem "container-$service" red "Container $service is missing." ;;
    *"(unhealthy)"*) problem "container-$service" red "Container $service is unhealthy: ${line#* }." ;;
    *" Up "* | *" Up"*) ;;
    *) problem "container-$service" red "Container $service is not running: ${line#* }." ;;
  esac
done

# Disks.
disks=$(df -P / "$DATA" | awk 'NR > 1 { sub("%", "", $5); printf "%s %d %.0f\n", $6, $5, $4 / 1048576 }')
while read -r mount used free; do
  [ -n "$mount" ] || continue
  [ "$used" -lt 85 ] || problem "disk$(echo "$mount" | tr '/' '-')" warn "Disk $mount is $used% full, $free GB free."
done <<EOF
$disks
EOF

# The nightly dump of readers' accounts, encrypted: only a .dump.gpg goes offsite (backup-offsite.sh),
# so a plain dump does not count as a fresh backup here (PRB-2152).
newest_backup=$(find "$DATA/backups" -name 'essenthos_app-*.dump.gpg' -printf '%T@ %f\n' 2>/dev/null | sort -n | tail -n 1)
backup_hours=
[ -z "$newest_backup" ] || backup_hours=$(( ($(date +%s) - ${newest_backup%%.*}) / 3600 ))
if [ -z "$backup_hours" ] || [ "$backup_hours" -ge 26 ]; then
  newest=$(ls -t "$DATA/backups" 2>/dev/null | grep '^essenthos_app-' | head -n 1)
  problem backup warn "No account backup in 26 hours. Newest: ${newest:-none}${backup_hours:+, $backup_hours h old}."
fi

# Server errors from the API: how many, then the commonest status and route.
fivexx=$(docker logs --since 10m essenthos-api-1 2>&1 | awk '/RequestTiming\[1\]/ && $5 ~ /^5/ { n++; k[$5 " " $3 " " $4]++ }
  END { print n + 0; for (x in k) print k[x] "× " x }')
errors=$(printf '%s\n' "$fivexx" | head -n 1)

# What the API logged since the last run, added to the day's counts (UTC day of this run): one line per
# route, "count ms errors route". The first run, or one after a gap of over an hour, starts ten minutes back.
if [ -z "$DRY" ]; then
  mkdir -p "$STATE/api"
  until_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)
  since_at=$(cat "$STATE/api/.since" 2>/dev/null || true)
  if [ -z "$since_at" ] || [ $(( $(date -u +%s) - $(date -u -d "$since_at" +%s 2>/dev/null || echo 0) )) -gt 3600 ]; then
    since_at=$(date -u -d '10 minutes ago' +%Y-%m-%dT%H:%M:%SZ)
  fi
  docker logs --since "$since_at" --until "$until_at" essenthos-api-1 2>&1 | awk '
    /RequestTiming\[1\]/ { k = $3 " " $4; c[k]++; split($6, t, "="); ms[k] += t[2]; if ($5 ~ /^5/) e[k]++ }
    END { for (x in c) printf "%d %d %d %s\n", c[x], ms[x], e[x] + 0, x }' >> "$STATE/api/$(date -u +%F)"
  echo "$until_at" > "$STATE/api/.since"
  find "$STATE/api" -type f -name '20*' -mtime +3 -delete 2>/dev/null
fi
if [ "$errors" -ge 10 ]; then
  problem api-5xx warn "API: $errors server errors (5xx) in 10 minutes.$US$(lines "$(printf '%s\n' "$fivexx" | tail -n +2 | sort -rn | head -n 3)")"
fi

# What readers' browsers reported, bots left out.
crash_rows=$(browser_alert crash)
crashes=$(printf '%s\n' "$crash_rows" | head -n 1)
[ "${crashes:-0}" -lt 3 ] \
  || problem browser-crash warn "Pages crashed for $crashes visitors in the last hour (bots left out).$US$(lines "$(printf '%s\n' "$crash_rows" | tail -n +2)")"
failed_rows=$(browser_alert api-failed)
failed=$(printf '%s\n' "$failed_rows" | head -n 1)
[ "${failed:-0}" -lt 30 ] \
  || problem browser-api warn "Readers' browsers saw $failed failed API calls in the last hour (bots left out).$US$(lines "$(printf '%s\n' "$failed_rows" | tail -n +2)")"

# The certificate.
until=$(echo | openssl s_client -connect 127.0.0.1:443 -servername essenthos.org 2>/dev/null | openssl x509 -noout -enddate 2>/dev/null | sed 's/notAfter=//')
tls_left=
if [ -n "$until" ]; then
  tls_left=$(( ($(date -d "$until" +%s) - $(date +%s)) / 86400 ))
  [ "$tls_left" -ge 14 ] || problem tls warn "TLS certificate for essenthos.org expires in $tls_left days."
fi

icon() { if [ "$1" = red ]; then printf '🔴'; else printf '⚠️'; fi; }

# The digest of yesterday (UTC), as one message.
digest() {
  day=$(date -u -d yesterday +%F)
  today=$(date -u +%F)
  from="'$day 00:00:00+00'"
  to="'$today 00:00:00+00'"
  window="e.created_at >= $from and e.created_at < $to"
  out="📊 Essenthos, $(date -u -d "$day" '+%a %-d %b %Y') (UTC)"
  if [ -z "$problems" ]; then
    out="$out$US✅ All checks pass now."
  else
    out="$out$US$(icon warn) Open now: $(printf '%s' "$problems" | cut -d'|' -f1 | tr '\n' ' ' | sed 's/ $//; s/ /, /g')"
  fi

  # Sessions by their label; a session with none (the label job was down) is counted apart.
  visits=$(sql essenthos_umami "select format('%s readers, %s page views · robots: %s visits, %s page views%s',
      count(distinct e.session_id) filter (where t.string_value = 'person'), count(*) filter (where t.string_value = 'person'),
      count(distinct e.session_id) filter (where t.string_value = 'robot'), count(*) filter (where t.string_value = 'robot'),
      coalesce(' · left without a goodbye: ' || nullif(count(distinct e.session_id) filter (where t.string_value = 'no-exit'), 0), '')
        || coalesce(' · not labelled: ' || nullif(count(distinct e.session_id) filter (where t.string_value is null), 0), ''))
    from website_event e left join session_data t on t.session_id = e.session_id and t.data_key = 'traffic'
    where e.event_type = 1 and $window;")
  out="$out$US👥 ${visits:-Visitors: no counts}"
  top=$(sql essenthos_umami "select count(*) || '  ' || e.url_path from website_event e
      join session_data t on t.session_id = e.session_id and t.data_key = 'traffic' and t.string_value = 'person'
    where e.event_type = 1 and $window group by e.url_path order by count(*) desc, e.url_path limit 5;")
  [ -z "$top" ] || out="$out${US}Readers' top pages:$US$(lines "$top")"

  # What the scraper page answered yesterday (deploy/Caddyfile, PRB-2185), from the proxy's scraper log:
  # "no requests" once the crawler has gone, which is when its ranges can be taken out again.
  scraper=$(docker exec essenthos-proxy-1 sh -c 'cd /var/log/caddy 2>/dev/null || exit 1
    for f in scraper*.log*; do [ -f "$f" ] || continue; case "$f" in *.gz) zcat "$f" ;; *) cat "$f" ;; esac; done' 2>/dev/null \
    | python3 -c '
import collections, json, sys
lo, hi = float(sys.argv[1]), float(sys.argv[2])
seen = 0; n = 0; ips = set(); nets = set(); agents = collections.Counter()
for line in sys.stdin:
    seen += 1
    try:
        d = json.loads(line)
    except ValueError:
        continue
    if not lo <= d.get("ts", 0) < hi:
        continue
    r = d.get("request", {})
    ip = r.get("client_ip") or r.get("remote_ip") or "?"
    n += 1; ips.add(ip); nets.add(ip.rsplit(".", 1)[0])
    agents[((r.get("headers") or {}).get("User-Agent") or ["-"])[0][:70]] += 1
if n:
    agent, count = agents.most_common(1)[0]
    print("%d requests from %d addresses in %d /24s; commonest agent (%d%%): %s" % (n, len(ips), len(nets), 100 * count // n, agent))
elif seen:
    print("no requests")
' "$(date -u -d "$day" +%s)" "$(date -u -d "$today" +%s)" 2>/dev/null)
  [ -z "$scraper" ] || out="$out$US🚧 Scraper page: $scraper"

  accounts=$(sql essenthos_app "select format('new %s, sign-ins %s (by %s), in all %s',
      (select count(*) from account where created_at >= $from and created_at < $to),
      count(*), count(distinct account_id), (select count(*) from account))
    from session where created_at >= $from and created_at < $to;")
  out="$out$US🔑 Accounts: ${accounts:-not read}"

  ai=$(sql essenthos_app "select format('%s questions (%s answered, %s from cache), \$%s spent; balance %s',
      count(*), count(*) filter (where state = 'answered'), count(*) filter (where cached),
      coalesce(round(sum(cost_usd), 4), 0),
      (select coalesce('\$' || round(b.amount_usd - coalesce((select sum(q.cost_usd) from ai_question q where q.at > b.at), 0), 2), 'not set')
         from (select 1) one left join lateral (select * from ai_balance_event order by at desc, id desc limit 1) b on true))
    from ai_question where at >= $from and at < $to;")
  [ -z "$ai" ] || out="$out$US🤖 AI search: $ai"

  crash_split=$(sql essenthos_umami "$(browser_events crash "$window")
    select format('%s visitors, %s bot sessions', count(distinct session_id) filter (where not is_bot),
      count(distinct session_id) filter (where is_bot)) from tagged;")
  failed_split=$(sql essenthos_umami "$(browser_events api-failed "$window")
    select format('%s from readers, %s from bots', count(*) filter (where not is_bot), count(*) filter (where is_bot)) from tagged;")
  out="$out$US💥 Crashes: ${crash_split:-not read}. Failed API calls: ${failed_split:-not read}."

  # The day's API counts, as the five-minute runs added them up.
  api=$(cat "$STATE/api/$day" 2>/dev/null | awk '
    { k = $4 " " $5; c[k] += $1; ms[k] += $2; e[k] += $3; n += $1; err += $3 }
    END {
      printf "total %d %d\n", n, err
      for (x in e) if (e[x] > 0) printf "err %d %s\n", e[x], x
      for (x in c) if (c[x] >= 20) printf "slow %d %d %s\n", ms[x] / c[x], c[x], x
    }')
  set -- $(printf '%s\n' "$api" | sed -n 's/^total //p')
  if [ -f "$STATE/api/$day" ]; then
    out="$out$US🖥 API: ${1:-0} requests, ${2:-0} server errors (5xx)."
  else
    out="$out$US🖥 API: no counts for the day (kept from 2026-12-04 on)."
  fi
  errs=$(printf '%s\n' "$api" | sed -n 's/^err //p' | sort -rn | head -n 3 | sed 's/^\([0-9]*\) /\1× /')
  [ -z "$errs" ] || out="$out$US$(lines "$errs")"
  slow=$(printf '%s\n' "$api" | sed -n 's/^slow //p' | sort -rn | head -n 3 \
    | awk '{ ms = $1; n = $2; $1 = ""; $2 = ""; sub(/^  /, ""); if (ms >= 1000) t = sprintf("%.1f s", ms / 1000); else t = ms " ms"; print $0 ": " t " avg over " n }')
  [ -z "$slow" ] || out="$out${US}Slowest routes (20+ requests):$US$(lines "$slow")"

  disk_line=$(printf '%s\n' "$disks" | awk '$1 != "" { printf "%s%s %d%% (%d GB free)", sep, ($1 == "/" ? "system" : "data"), $2, $3; sep = ", " }')
  out="$out$US💾 Disk: $disk_line"
  version=$(curl -s -m 10 --resolve essenthos.org:443:127.0.0.1 "$SITE/v1/health/version")
  release=$(printf '%s' "$version" | sed -n 's/.*"release":{"name":"\([^"]*\)".*/\1/p')
  api_commit=$(printf '%s' "$version" | sed -n 's/.*"commit":"\([0-9a-f]\{8\}\).*/\1/p' | head -n 1)
  web_commit=$(env_value WEB_IMAGE | sed -n 's/.*:\([0-9a-f]\{8\}\).*/\1/p')
  out="$out$US📦 Corpus ${release:-?}, API ${api_commit:-?}, web ${web_commit:-?}"
  out="$out$US🗄 Backup ${backup_hours:-?} h old. TLS ${tls_left:-?} days left."
  say "$out"
}

if [ -n "$DIGEST" ]; then
  digest
  exit 0
fi

if [ -n "$DRY" ]; then
  echo "checked: errors=$errors crashes=${crashes:-} failed=${failed:-} backup_hours=${backup_hours:-} tls_left=${tls_left:-}"
  printf '%s' "$problems" | while IFS='|' read -r key level message; do
    [ -n "$key" ] || continue
    printf 'problem %s:\n%s %s\n\n' "$key" "$(icon "$level")" "$(printf '%s' "$message" | tr "$US" '\n')"
  done
  [ -n "$problems" ] || printf 'nothing wrong\n\n'
fi

# Tell what is new, what lasts, and what is gone. A dry run reads the state and writes none.
[ -n "$DRY" ] || mkdir -p "$STATE"
now=$(date +%s)
printf '%s' "$problems" | while IFS='|' read -r key level message; do
  [ -n "$key" ] || continue
  file="$STATE/$key"
  count=1
  sent=0
  [ -f "$file" ] && { count=$(( $(sed -n 1p "$file") + 1 )); sent=$(sed -n 2p "$file"); }
  if [ "$count" -ge 2 ] && { [ "$sent" -eq 0 ] || [ $((now - sent)) -ge 21600 ]; }; then
    if [ "$sent" -eq 0 ]; then say "$(icon "$level") $message"; else say "$(icon "$level") Still: $message"; fi
    sent=$now
  elif [ -n "$DRY" ]; then
    printf 'not sent this run: %s (seen %s run(s) in a row)\n\n' "$key" "$count"
  fi
  [ -n "$DRY" ] || printf '%s\n%s\n%s\n' "$count" "$sent" "$message" > "$file"
done
for file in "$STATE"/*; do
  [ -f "$file" ] || continue
  key=$(basename "$file")
  if ! printf '%s' "$problems" | grep -q "^$key|"; then
    # The message's first line: the examples under it were the problem's, not its end.
    [ "$(sed -n 2p "$file")" -eq 0 ] || say "✅ Resolved: $(sed -n 3p "$file" | cut -d"$US" -f1)"
    [ -n "$DRY" ] || rm -f "$file"
  fi
done

# Once a day, at 7:00 UTC (9:00 in Kyiv), the digest of yesterday.
today=$(date -u +%F)
if [ "$(date -u +%H)" = "07" ] && [ "$(cat "$STATE/.daily" 2>/dev/null)" != "$today" ]; then
  if [ -n "$DRY" ]; then
    echo "the digest is due this hour; watch.sh --dry --digest shows it"
  else
    echo "$today" > "$STATE/.daily"
    digest
  fi
fi

# The log stays small.
log="$DATA/logs/watch.log"
if [ -z "$DRY" ] && [ -f "$log" ] && [ "$(wc -c < "$log")" -gt 1000000 ]; then
  tail -n 2000 "$log" > "$log.tmp" && mv "$log.tmp" "$log"
fi
