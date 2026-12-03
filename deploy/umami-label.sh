#!/bin/sh
# Writes on every Umami session one property, `traffic`, so the dashboard can show readers without robots
# (a filter or saved segment "Session data: traffic is person") while nothing is deleted. Owner 2026-12-03
# (FTR-2005): robots are filtered in the dashboard, not dropped before counting and not judged by clicks.
#
#   person   the browser said goodbye to a page at least once: it sent the reading report (page-read) or the
#            speed report, which the site sends when the reader moves to another page, hides the tab or
#            closes it, touched or not; or the reader used something (search, a word, a setting, panes...).
#   robot    the fingerprint of a known robot, without a referrer:
#            - since 2026-12-02 a headless Chrome on residential proxies, Chrome / Windows 10 / en-US with
#              exactly eight screen sizes, before any goodbye;
#            - for weeks a renderer on Linux / 1920x1080 / en-US that opens one deep page from residential
#              addresses all over the world, says goodbye within seconds and uses nothing (its crash reports
#              name Chrome 158, a version that does not exist); it is a robot even with a goodbye, unless it
#              used something.
#   no-exit  the session's day is over and the browser never said goodbye: other robots, and now and then a
#            phone whose browser the system killed.
# A session still open with no goodbye has no label yet; it gets one as soon as it says goodbye or its day
# ends (Umami starts a new session every day, SALT_ROTATION=day). A later goodbye turns robot into person.
#
# Run from deploy's crontab on the host every ten minutes (deploy/README.md, "Which sessions are readers"):
#   */10 * * * * /bin/sh /srv/essenthos/deploy/umami-label.sh >> /srv/essenthos/logs/umami-label.log 2>&1
#
#   umami-label.sh            the sessions with events in the last two days
#   umami-label.sh --all      every session the counter holds (run after a rule changes)
#   umami-label.sh --remove   deletes every `traffic` label, and nothing else
set -eu

DB_CONTAINER=${DB_CONTAINER:-essenthos-db-1}
psql_umami() {
    docker exec -i "$DB_CONTAINER" sh -c 'psql -v ON_ERROR_STOP=1 -q -At -F " " -U "$POSTGRES_USER" -d essenthos_umami '"$*"
}
say() { echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) umami-label: $*"; }

case "${1:-}" in
    --remove)
        n=$(echo "with gone as (delete from session_data where data_key = 'traffic' returning 1) select count(*) from gone;" | psql_umami)
        say "removed $n traffic labels"
        exit 0
        ;;
    --all) days=36500 ;;
    "") days=2 ;;
    *) echo "usage: umami-label.sh [--all | --remove]" >&2; exit 2 ;;
esac

out=$(psql_umami -v days="$days" <<'SQL'
set statement_timeout = '300s';
with seen as (
    select e.session_id,
        count(*) filter (where e.event_type = 5
            or e.event_name in ('page-read', 'search', 'word', 'setting', 'panes', 'chapter-context', 'phone-fan',
                                'registration-started', 'registration-finished')) as goodbyes,
        count(*) filter (where coalesce(e.referrer_domain, '') <> '') as referred,
        count(*) filter (where e.event_name in ('search', 'word', 'setting', 'panes', 'chapter-context', 'phone-fan',
                                                'registration-started', 'registration-finished')) as used
    from website_event e
    where e.created_at > now() - (:'days' || ' days')::interval
    group by e.session_id
),
judged as (
    select s.session_id, s.website_id, s.created_at,
        case
            when s.os = 'Linux' and s.screen = '1920x1080' and s.language = 'en-US' and seen.referred = 0
                and seen.used = 0 then 'robot'
            when seen.goodbyes > 0 then 'person'
            when s.browser = 'chrome' and s.os = 'Windows 10' and s.language = 'en-US' and seen.referred = 0
                and s.screen in ('2560x1440', '3840x2160', '1366x768', '1440x900', '1536x864', '1680x1050',
                                 '1920x1080', '1280x720') then 'robot'
            when s.created_at < (date_trunc('day', now() at time zone 'utc') at time zone 'utc') then 'no-exit'
        end as label
    from seen join session s on s.session_id = seen.session_id
),
written as (
    insert into session_data (session_data_id, website_id, session_id, data_key, string_value, data_type, created_at)
    select gen_random_uuid(), website_id, session_id, 'traffic', label, 1, created_at
    from judged where label is not null
    on conflict (session_id, data_key) do update set string_value = excluded.string_value
        where session_data.string_value is distinct from excluded.string_value
    returning string_value
)
select string_value, count(*) from written group by 1 order by 1;
SQL
)
say "labelled (last $days days): $(echo "$out" | tr '\n' ',' | sed 's/,$//; s/^$/nothing new/')"
