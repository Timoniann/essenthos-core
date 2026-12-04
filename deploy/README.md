# The server

One Hetzner machine runs production in containers: Postgres, the API, the reader, Caddy in front, a
nightly backup, the nightly housekeeping of what must not be kept, and optionally the page counter. No dev runs on it (TSK-1002): the rehearsal of a
publication is the same stack on the workstation (**Rehearsal**, below). Access, state and history of
the machine are in the guide `production-server`; the corpus's publication is DOC-0203; the page
counter is DOC-0211.

    http://2.29.125.205    the reader and its API at /v1, plain http, no sign-in   (SITE_IP)
    essenthos.org          the reader and its API at /v1, with TLS                  (SITE_DOMAIN)
    api.essenthos.org      the same API, for the mobile app and other clients      (API_DOMAIN)

Four things reach the server, separately, all from the workstation; the server pulls nothing of ours
and needs neither git nor a registry login:

- **the images**: `scripts/send-images.ps1` checks each commit, builds the API image from an
  essenthos-core commit and the reader's from an essenthos-web commit, and loads them into the server's
  Docker as `essenthos-api:<commit>` and `essenthos-web:<commit>`;
- **the code**: `scripts/deploy.ps1` copies this folder's files as that commit holds them and starts
  the images by those tags (**Shipping code**);
- **the corpus**: `forge publish`, which also sends the pictures its rows name into
  `/srv/essenthos/images/corpus` (**Shipping the corpus**);
- **the downloads**: `forge export`, then `forge publish` or `forge publish-downloads` (**The downloads**).

## The machine

Hetzner Cloud, Helsinki: **x86_64** (not Arm64), 2 vCPU, 3.7 GiB of memory with a 4 GB swap file, a
38 GB system disk, and an **80 GB Hetzner Volume** (`HC_Volume_107312837`) that `/etc/fstab` mounts at
`/srv/essenthos`. The images are built for `linux/amd64` (`send-images.ps1 -Platform`, its default).

Everything the server keeps is under `HOST_DATA_ROOT=/srv/essenthos`, on the volume. Docker's own data
(the images and the container logs) is not under it and stays on the system disk.

| Under /srv/essenthos | What |
|---|---|
| `deploy/` | this folder's files and `.env` |
| `postgres/` | the database: the served corpus (and the incoming one during a publication), the accounts, the page counts |
| `releases/` | the release dumps `forge publish` uploads; it removes the ones no longer needed (**Shipping the corpus**) |
| `images/corpus/`, `downloads/` | the pictures and the downloads `forge publish` sends |
| `backups/`, `backup-key/`, `rclone/` | the encrypted dumps, the public key, the off-site remote |
| `caddy/` | certificates |
| `logs/caddy/` | the access log and its compressed days (**Reading the logs**) |
| `maintenance/` | the updating page's switch (**The updating page**) |

Nothing on the volume is unique but the accounts, which the backups protect (**Backups**). The corpus is
an artefact, published again from the workstation. Hetzner's own server backups (+20%) are optional, and
they do not include a volume.

### Memory

The budget is chosen in `.env`, never by editing `compose.yaml`. Each value left out takes the 8 GB
machine's default; `env.example` holds the 4 GB machine's, which this server runs:

| `.env` | 4 GB (this server) | 8 GB (default) |
|---|---|---|
| `DB_MEM_LIMIT` | 2g | 4g |
| `DB_SHARED_BUFFERS` | 768MB | 2GB |
| `DB_EFFECTIVE_CACHE_SIZE` | 1536MB | 3GB |
| `DB_WORK_MEM` | 16MB | 32MB |
| `DB_MAINTENANCE_WORK_MEM` | 256MB | 256MB |
| `DB_PARALLEL_WORKERS` (per gather) | 1 | 2 |
| `DB_SHM_SIZE` | 512mb | 1gb |
| `API_MEM_LIMIT` | 1g (768m until 2026-12-04, PRB-2185) | 1g |
| `WEB_MEM_LIMIT` | 128m | 128m |
| `UMAMI_MEM_LIMIT` | 512m | 512m |
| `UMAMI_NODE_HEAP_MB` | 256 | 256 |

The limits add up to 3.1 GiB (3.6 with Umami) of the machine's 3.7, which leaves about 180 MB for Ubuntu,
Docker, Caddy and the backup container, with the swap file as the safety net. A limit is not use:
Umami measured on the rehearsal (2026-11-01, Postgres 18.1, no corpus) holds 75 to 180 MiB at rest from
cold, 125 to 265 MiB at rest after a burst, under 300 MiB during 5,000 events at 139 to 177 a second, and never
hit its limit's kill. With a 128 MB heap it dies at start: V8 needs more than that to load. What it holds comes
out of the corpus's page cache. Why the 8 GB figures are what
they are is in `compose.yaml` (TSK-0920, PRB-0926). On 4 GB, heavy requests (search, the parallel view,
entity pages) are slower; the owner accepts that for the alpha. Time them once on the server and record
the figures on TSK-1002; if they take seconds, rescale the machine and drop the `DB_*`/`*_MEM_LIMIT`
lines. Restoring a release builds one index per parallel `pg_restore` job, each with up to
`maintenance_work_mem`: four jobs at 256MB beside 768 MB of shared buffers come close to the 2g limit,
which is why Forge's `prod` target restores with two (`Publish:Targets:prod:RestoreJobs`).

### Disk

Production keeps **two corpus copies** during a publication (`Publish:Targets:prod:Copies` is 2, core
commit 8aa7921d): the new release is restored as `corpus_incoming` beside the served `corpus`, checked
there, and renamed into place while the API is stopped for a few seconds; the copy it replaced is then
dropped. Between publications there is one copy. No previous copy is kept, so a rollback is publishing the
earlier release again from the workstation (**Shipping the corpus**).

A restored release measured 25 GB in Postgres on 2026-10-30, so a publication needs about 50 GB of the
volume for the corpus, beside the release dumps, the pictures (~180 MB), the downloads, the backups and
the access logs. The 38 GB system disk holds the system and Docker's images (about 0.4 GB per API image
and 0.3 GB per reader image kept). Check `df -h / /srv/essenthos` before a publication. When it no longer
fits: **When more space is needed**, below.

History: until 2026-10-30 the data was on the 38 GB system disk with one copy (the restored corpus was
expected at 12–15 GB). It measured 25 GB, so the owner added the volume and the data was moved onto it
(rsync; the old copy was removed after the first publication succeeded).

### Firewall

Hetzner's Cloud Firewall, when the owner sets it up, allows 22, 80 and 443 (TCP) and 443 (UDP) inbound
and nothing else. ufw is no protection here: **Docker's published ports bypass ufw**, so whatever
compose publishes on `0.0.0.0` is open whatever ufw says. That is why Postgres (5432) is published on
`127.0.0.1` only and reached through an ssh tunnel (Forge's gate opens one); the counter's dashboard is
served by Caddy at `STATS_DOMAIN`. Keep any new port on `127.0.0.1`.

## Addresses: the bare IP and the domain

`.env` names where the site answers, and Caddy serves only what it names:

| `.env` | Serves |
|---|---|
| `SITE_IP=2.29.125.205` | `http://2.29.125.205`: the reader, the API at `/v1`, the downloads. Plain http. |
| `SITE_DOMAIN`, `API_DOMAIN`, `ACME_EMAIL` | the reader on the domain and the API on its own hostname, with TLS |

Both can be on at once. **While there is no domain**, `.env` has `SITE_IP=2.29.125.205` and
`SITE_DOMAIN`, `API_DOMAIN` and `ACME_EMAIL` empty (the lines present, with nothing after `=`). The
reader calls the API on its own origin (`/v1`), so nothing in the images depends on the address.

On the bare address:

- **sign-in is not offered**: the proxy answers `/v1/auth/providers` with none, since Google and
  GitHub send a reader back only to a registered https address;
- **nothing is indexed**: every answer says `noindex` and `robots.txt` keeps crawlers out;
- with no domain set, each page's canonical and language links name the address it was asked on; once
  the domain is set, they name the domain on both.

**Switching the domain on**, once it is bought:

1. DNS: A records (and AAAA for `2a01:4f9:c015:b780::1`) for the domain and `api.` pointing at the
   server.
2. `.env`: `SITE_DOMAIN=essenthos.org`, `API_DOMAIN=api.essenthos.org`, `ACME_EMAIL=<address>`.
   Keep `SITE_IP` to go on answering on the address, or empty it.
3. `cd /srv/essenthos/deploy && docker compose up -d`: the proxy and the API are recreated with the
   new values, and Caddy obtains the certificates on its first request to each name (ports 80 and 443
   must be open and the names must resolve first). The certificates are kept in `caddy/`.
4. Sign-in, if wanted: the provider's callback is `https://<domain>/v1/auth/google/callback` (and
   `/github/callback`); then `GOOGLE_CLIENT_ID`/`_SECRET`, `GITHUB_CLIENT_ID`/`_SECRET` in `.env` and
   `docker compose up -d api`.
5. Search engines: **Search engines: once, by the owner**, below.

## The updating page

While the switch is on, every site answers every request with a short page in Ukrainian, English,
German and Spanish, status **503** with `Retry-After: 300`, so a reader sees "we are updating" and a
crawler comes back later. Only `/v1/health/*` still reaches the API, so a publisher can watch it
come back. The switch is a file; Caddy looks for it on every request, so it takes effect at once, with
no reload:

    ssh deploy@2.29.125.205 'mkdir -p /srv/essenthos/maintenance && touch /srv/essenthos/maintenance/on'   # on
    ssh deploy@2.29.125.205 'rm -f /srv/essenthos/maintenance/on'                                           # off

`forge publish` to a target that keeps one copy (`Copies: 1`, the rehearsal on the workstation) turns it
on while the corpus is replaced and off after (`Publish:Targets:<target>:Maintenance`, default
`maintenance/on` under the target's data root). Production keeps two copies, so its publication does not
put the page up; the switch is there for work done by hand. The page is in the Caddyfile (`&(updating)`).
`deploy.ps1` makes the folder as the deploy user; a folder Docker makes for a mount is root's, and the
`touch` above would be refused.

## Shipping code

There is no CI: GitHub keeps the repositories and builds nothing (NOT-0213). The checks on the
workstation are the gate, and the images are built there from the exact commits that passed:

    $core = git -C essenthos-core rev-parse main
    $web  = git -C essenthos-web  rev-parse main

    # check, build and send: the checks on a temporary worktree at each commit, docker build from the
    # commit as committed, docker save | ssh docker load
    ./scripts/send-images.ps1 -Server deploy@2.29.125.205 -Commit $core -WebCommit $web

    # start them: deploy/ from the core commit, the two tags into .env, docker compose up -d
    ./scripts/deploy.ps1 -Server deploy@2.29.125.205 -Environment prod -Commit $core -WebCommit $web

Each image is optional (`-Commit` alone or `-WebCommit` alone). `-SkipChecks` sends without checking;
a tag the server already has is refused unless `-Force`; both scripts take `-WhatIf`. `deploy.ps1`
refuses before touching anything when `.env` is missing or a tag was not sent. Images are built for
`linux/amd64`. Measured 2026-10-29: about ten minutes for both, 110 MB sent per image at ~5 MB/s.

**The previous builds' scripts stay.** A deploy with `-WebCommit` copies the `/assets` of the reader
it replaces and of the one it starts into `/srv/essenthos/web-assets` (`keep-assets.sh`), and the web
container serves that folder behind its own `/assets`, so a tab left open across the deploy, or a
search engine rendering with an entry script it cached, still loads. A file no deploy has copied for
21 days is deleted then (`KEEP_DAYS`); about 15 MB holds two builds. A file in neither is a plain 404.
Check after a deploy: asset 404s in the Caddy log, Googlebot's (`66.249.*`) above all, should be about 0.

**Rollback** is `deploy.ps1` with the previous hashes: sent images stay until removed by hand
(`docker image rm essenthos-api:<old commit>`, never the two named in `.env`). Keep the last few and
prune when `df -h /` asks for it.

## Shipping the corpus

A corpus reaches production only after the **rehearsal** on the workstation has taken the same release
(owner, 2026-10-29): Forge's `prod` target names `rehearsal` as the one a release must reach first
(`Publish:Targets:prod:After`).

    forge release                    # verify this machine's corpus, label it, dump it into .releases/
    forge publish --to rehearsal     # the rehearsal stack below; look at it
    forge publish --to prod          # two copies: restored beside the served one, then swapped in

**Withdrawn texts.** A text whose rights holder grants no licence is withdrawn
(`Essenthos.Corpus/Corpus/WithdrawnTexts.tsv`, today CSP2009 and SCH1951, TSK-2136): it stays in this machine's
corpus, read and mapped, marked "not published" in the reader, the texts list and the console, and no release carries
it. While the corpus holds one, `forge release` makes the release from a copy, `<db>_published` on the same server:
the corpus is copied (`pg_dump -Fd | pg_restore`, both in parallel), the withdrawn texts are deleted with every row that
stands on them by a key or names one of their words, verses or texts without one, the records' spellings, cards and
family documents, the chapter context, the release's facts and every page document are made again from the copy (the
store is read, never written), every table the release carries is read for the slugs, and only then is the copy
measured, labelled and dumped. The copy is dropped afterwards (`--keep-copy` keeps it to look at). The working
database is not touched. Every publication's checks also refuse a restored release that holds a withdrawn text, a
fact or a measurement naming one. The first release after the withdrawal goes out whole if the difference is over half
the dump; the publication after it goes by difference as before. A text leaves the list on the day its rights holder
grants it.

What `forge publish --to prod` does, in order:

1. checks the dump's SHA-256 against its record and uploads it into `/srv/essenthos/releases`, unless a
   file with that hash is already there (an interrupted upload is resumed by publishing again);
2. sends the pictures and the downloads the server lacks;
3. restores the release into `corpus_incoming` with two `pg_restore` jobs, runs `VACUUM ANALYZE`, and
   checks its label, its pictures and every reader's bookmark. The gate (`forge verify`'s measure) is not
   run again on the server for a release the rehearsal already took, which ran it on the same bytes
   (owner, 2026-10-30);
4. grants the API's role reading, stops the API, renames `corpus` aside and `corpus_incoming` to
   `corpus`, starts the API, and drops the replaced copy;
5. records the publication in `.releases/<name>.published` on the workstation;
6. removes the release dumps the server no longer needs (below).

The first publication, release 20261029a on 2026-10-30, took 1,710 s for upload, restore and swap, with
the API stopped for 7.8 s. Every Forge command takes `--dry-run`. The first publication sends every
picture (~180 MB); later ones only what changed. Until the first publication the API answers
`/v1/health/ready` with 503.

**Rollback** is `forge rollback --to prod`: production keeps no previous copy, so it publishes again the
release this workstation published to it before the one it serves (read from the `.published` ledgers),
which needs no rehearsal because production has served it. `forge publish --to prod --release <name>`
publishes any earlier one (`forge releases` lists them).

**Old uploads.** Once a publication is in place, Forge removes from `releases/` every release dump except
the live release's, the one served before it (so a rollback does not upload it again), and any dump named
after both (an upload a later publication has not finished). Before removing anything it reads back the
release the live `corpus` says it is, and it removes nothing, saying why, when that is not the release
just published, when the dump just published is not in the folder, or when the workstation's ledger names
no release served before it. A file not named like a release dump (`yyyymmdd`, a letter, `.dump`) is
never touched. Each kept and removed file is named in the log. A failure here is logged and does not fail
the publication, which has succeeded by then.

The Forge reads `Publish:Targets:prod:Ssh` from its user secrets. A shell that cannot see them (an agent's)
passes it in the environment: `Publish__Targets__prod__Ssh=deploy@2.29.125.205`.

## Rehearsal

The same `compose.yaml` on the workstation, with `compose.rehearsal.yaml` for what a Windows Docker
needs (Postgres in a named volume). Its `.env.rehearsal` beside them is `env.example` with
`COMPOSE_PROJECT_NAME=essenthos-rehearsal` (the container names Forge's `rehearsal` target uses),
`HOST_DATA_ROOT` at the checkout's `.rehearsal` folder (the target's `DataRoot`), ports of its own
(`PROXY_HTTP_PORT`, `PROXY_HTTPS_PORT`, `POSTGRES_HOST_PORT`, clear of 5278–5289 and 5437–5439),
`SITE_IP=localhost`, the images to rehearse, and passwords made for it:

    docker compose --env-file .env.rehearsal -f compose.yaml -f compose.rehearsal.yaml up -d

`SITE_IP=localhost` serves the address mode at `http://localhost:<PROXY_HTTP_PORT>`; a
`SITE_DOMAIN` ending in `.localhost` serves the domain mode with Caddy's own local certificates. A
deploy, a publication, the updating page and a rollback are run here before anything changes on the
server.

Docker Desktop does not show what an IPv6 reader's connection looks like: its machine has no listener on
`[::]` for a published port. To see that, run the same compose file in a `docker:<server's version>-dind`
container with a client network given a public-looking IPv6 subnet (**Readers on IPv6**).

## Once: the machine

Done on 2026-10-29 as root, on the owner's word (guide `production-server`): Ubuntu 26.04, Docker and
Compose from Docker's apt repository, the 4 GB swap file, fail2ban, Docker's log rotation, the user
`deploy` in the `docker` group with the owner's key, and `/srv/essenthos` owned by `deploy`. On
2026-10-30 the 80 GB volume was added and `/srv/essenthos` moved onto it (**When more space is needed**),
and steps 1 to 3 below were done: the first deploy, and release 20261029a published. The steps, for a
new machine:

1. **`.env`**: copy `env.example` to `/srv/essenthos/deploy/.env` and fill it in. Every password
   fresh (`openssl rand -base64 32 | tr -d '/+='`). The Postgres passwords are read once, when the
   database is first created; changing one later is `ALTER ROLE`.
2. **On the workstation**, where Forge publishes:

        dotnet user-secrets set "Publish:Targets:prod:Ssh" "deploy@2.29.125.205" --project Essenthos.Forge
        dotnet user-secrets set "Publish:Targets:prod:Password" "<POSTGRES_PASSWORD>" --project Essenthos.Forge

3. **First deploy and first corpus**: `send-images.ps1`, `deploy.ps1`, then **Shipping the corpus**.
4. **The backup key** (**Backups**, below), and the firewall when the owner wants it.

## Every time

| To | Run |
|---|---|
| check, build and send the images | `scripts/send-images.ps1 -Server deploy@2.29.125.205 -Commit <sha> [-WebCommit <sha>]` |
| ship code | `scripts/deploy.ps1 -Server deploy@2.29.125.205 -Environment prod -Commit <sha> [-WebCommit <sha>]` |
| undo a code deploy | `scripts/deploy.ps1` with the previous commits |
| ship a corpus | `forge release`, `forge publish --to rehearsal`, a look, `forge publish --to prod` |
| undo a corpus | `forge rollback --to prod`, or `forge publish --to prod --release <earlier>` |
| ship the downloads alone | `forge export`, `forge publish-downloads --to rehearsal`, then `--to prod` |
| see what is where | `forge releases`, `forge releases --on prod` |
| look at the server | `ssh deploy@2.29.125.205 'df -h / /srv/essenthos; free -h; cd /srv/essenthos/deploy && docker compose ps'` |

The owner's console (`Essenthos.Desk`) has a Deployment section that runs the same commands behind a
confirmation and records each run in `owner-changes.jsonl`; it reads what runs from
`/v1/health/version` and `/version.json`, which the images carry from `SOURCE_COMMIT`. Its code action
runs `deploy.ps1 -SendImages`, which checks, builds and sends whichever image the server lacks first.

Run `send-images.ps1` and `deploy.ps1` from PowerShell, not Git Bash: under Git Bash's PATH `tar` is GNU
tar, which reads `C:\...` as a remote host.

## The downloads

The texts that may be passed on, one file per text with its attribution beside it, made on the
workstation by `forge export` (into `.exports`, with a `manifest.json` naming each file's size and
checksum) and sent by `forge publish` with the corpus or by `forge publish-downloads` alone. They land in
`/srv/essenthos/downloads` and are served at `/downloads/…` on every address of the site; the API lists
them at `/v1/downloads`.

The send checks the export against its manifest and sends nothing if a file is missing or differs; sends
only files the server lacks (a name carries the first digits of its checksum, so a changed file is a new
name); swaps the new manifest in, in one move, once every file it names is there; and only then removes
files no manifest names. So the list the site shows never names a missing file. A text's file is served
under its plain name and may be cached for a year; the manifest for five minutes; nothing lists a folder.

## Pages for search engines and link previews

Crawlers do not reliably run the reader's script, so the API writes every page first: title,
description, canonical and language links, Open Graph tags, structured data and the page's essentials
inside `#root`. Caddy routes it (`(pages)` in the Caddyfile):

| Request | Goes to |
|---|---|
| `/v1/*` | the API |
| `/robots.txt`, `/sitemap.xml`, `/sitemaps/*` | the API, as `/v1/robots.txt` and so on |
| `/assets/*`, and anything with a file extension | the web container |
| every other `GET` (a page) | the API, as `/v1/pages/<the address>` |

A page the API answers with a server error or a refusal (429), or that it cannot be connected to for two
seconds, is served by the web container as the plain application, so the API restarting costs the preview
and never the page; it is answered as 503 with `Retry-After: 120`, so a search engine comes back for the page
instead of indexing the bare application as it. A slow answer is waited for: the two seconds bound only the
retries of a refused connection. `/v1/pages` draws on its own rate limit (`RateLimits:Pages`, 300 a minute,
a burst of 100 per address), apart from the API calls the page's script makes.
A new public page of the reader needs its address in `PageSections` (`Essenthos.Answers/Pages/PageAddress.cs`).

### Search engines: once, by the owner

On the domain only; the bare address asks not to be indexed.

1. **Google Search Console**: a *Domain* property for the domain, verified by the DNS TXT record it
   shows; then submit `https://<domain>/sitemap.xml`.
2. **Bing Webmaster Tools**: *Import from Google Search Console*.
3. **IndexNow** (Bing, Yandex and others): `openssl rand -hex 16` into `.env` as `INDEXNOW_KEY`,
   `docker compose up -d proxy`, check `https://<domain>/<key>.txt`; after a publication,
   `./scripts/indexnow.ps1 -Key <key> -All` (or `-Sitemap <list>` for what changed).

## Readers on IPv6

Docker forwards a published port to a container's IPv6 address and keeps the client's address, but a
container with none gets the connection through `docker-proxy`, from the bridge's address, and every IPv6
reader looks like one. So the proxy alone also sits on the network `edge`, which is IPv6 and nothing else.
IPv4 readers and the proxy's way to the API are unchanged: the API believes only `10.89.0.2`, and its name
resolves only on `default`.

`dockerd` turns `net.ipv6.conf.all.forwarding` on when `edge` is created. On a host that takes its IPv6
default route from router advertisements that would lose the route; this server has `accept_ra=0` and a
static address. Check it before relying on this anywhere else.

From outside, on a network with IPv6 (a phone without Wi-Fi, a VPS): open a page, then look at the last
line of the access log, whose `remote_ip` must be that network's /48 and not `10.89.…`. Every IPv6 reader
then also has a rate-limit bucket per /64 and a country.

To undo it: deploy the previous commit, whose compose file has no `edge`, or remove `edge: {}` from the
proxy's networks in `/srv/essenthos/deploy/compose.yaml`, then `docker compose up -d proxy`, then
`docker network rm essenthos_edge`. Removing the AAAA records is the other way out: IPv6-only readers
without NAT64 lose the site, everyone else falls back to IPv4 at once.

## Reading the logs

**Who asks for the crawler pages**: the API's log names, for `/v1/pages` alone, the path and the User-Agent of
every answer that is not a 200 and of one 200 in ten, with no query and no client address. About 30,000 lines
a day at today's traffic, so the 100 MB the log keeps lasts some days. The commonest callers and addresses of the redirects:

```bash
docker logs --since 24h essenthos-api-1 2>&1 | grep 'RequestTiming\[2\]' > /tmp/pages.log
grep -o ' agent=.*' /tmp/pages.log | sort | uniq -c | sort -rn | head -20
grep ' page 308 ' /tmp/pages.log | awk '{print $6}' | sort | uniq -c | sort -rn | head -20
```

Multiply a 200's count by ten. `RequestTiming__PageAddresses=false` on the API takes the line out.

**The access log**: one JSON line per request in `/srv/essenthos/logs/caddy/access.log`, written by Caddy
as root, with time, method, host, path, status, duration and size, and the address cut to its /24 or /48.
No query and no headers. `housekeeping` compresses the day into `daily-<date>.log.gz` each night at 02:00
UTC and removes what is older than `ACCESS_LOG_KEEP_DAYS` (28), and Caddy rolls the file at 100 MiB,
keeping 5. From `/srv/essenthos/deploy`:

    docker compose exec proxy tail -f /var/log/caddy/access.log
    # the slowest requests of today, by path
    docker compose exec -T proxy cat /var/log/caddy/access.log |
      jq -r '[.duration, .status, .request.method, .request.uri] | @tsv' | sort -rn | head -20
    # the requests per status of an earlier day
    docker compose exec -T housekeeping sh -c 'gzip -dc /logs/daily-2026-11-01.log.gz' | jq .status | sort | uniq -c

Whatever Caddy logs beyond that goes to `docker compose logs proxy`, through the same filter.

**Slow statements**: every statement over 500 ms, in `docker compose logs db`, with its text and duration
and without its parameters, since a slow search's are a reader's own words. To see them while debugging,
in one session: `SET log_parameter_max_length = -1`.

    docker compose logs --since 1h db | grep 'duration:'

**What each kind of statement costs**, once the database has started with `pg_stat_statements` loaded.
`shared_blk_read_time` is there because of `track_io_timing`: it is the time spent waiting for the disk,
which on this machine is most of a slow read. Numbers count from `pg_stat_statements_reset()` or the last
start.

    docker compose exec -T db psql -U postgres -c "
      SELECT d.datname, s.calls, round(s.total_exec_time) AS total_ms, round(s.mean_exec_time) AS mean_ms,
             round(s.shared_blk_read_time) AS disk_ms, s.shared_blks_read, left(s.query, 80) AS query
      FROM pg_stat_statements s JOIN pg_database d ON d.oid = s.dbid
      ORDER BY s.total_exec_time DESC LIMIT 20"

**The settings** are written by `initdb/20-observability.sh` with `ALTER SYSTEM` rather than as flags in
`compose.yaml`, because a changed flag recreates the database's container at the next deploy, and a restart
costs readers the cache. On a database older than the script, once, without a restart:

    docker compose exec -T db sh /docker-entrypoint-initdb.d/20-observability.sh

| Setting | Takes effect |
|---|---|
| `log_min_duration_statement`, `log_parameter_max_length`, `track_io_timing` | at once, on the reload in the script |
| `shared_preload_libraries = pg_stat_statements`, `pg_stat_statements.max` | at the next start of the database |

Until that start, `SELECT * FROM pg_stat_statements` answers that the library is not loaded, and nothing
else differs. **Do not restart for it alone.** A restart drops 768 MB of shared buffers and every open
connection: the API answers errors for the seconds Postgres takes to come back, the first read of each
chapter goes to the disk again (7.6 s for two texts on this budget, PRB-1375), and the counts the API warmed
up are read again when the API itself is restarted. The next rescale or Postgres upgrade brings it. To undo:
`ALTER SYSTEM RESET` each, then `SELECT pg_reload_conf()`, and the library leaves at the next start.

## The database's extensions

The corpus uses `pg_trgm`. `initdb/00-extensions.sh` creates it in `template1` when the data directory
is first created, so every database restored later has it. On a Postgres created before that script:

    docker compose exec db psql -U postgres -d template1 -c 'CREATE EXTENSION IF NOT EXISTS pg_trgm;'

## Page counts

Off until turned on. Umami on this machine records each page view of production's: page, referring
page, browser, system, device, screen, language, country, region, city, under a code made of the address,
browser, date and `UMAMI_APP_SECRET`, with no cookie and without writing the address.

**To turn it on**: the reader's image built with `send-images.ps1 … -AnalyticsEndpoint /count` (`-Force` to
resend a tag) and deployed; `.env`: `COMPOSE_PROFILES=analytics` (`offsite,analytics` with the off-site copy),
`SITE_UMAMI=on`, `UMAMI_DB_PASSWORD`, `UMAMI_ADMIN_PASSWORD` and `UMAMI_APP_SECRET`, each fresh; then
`docker compose up -d`. Nothing else is done by hand. Its one-shots make
its role and database, migrate them, put the admin's password in place of the default, and make the site's
row, before the server starts. Sign in at `STATS_DOMAIN` as `admin` (the password is in `.env`, on the
server, read with an editor and not printed). It is in the nightly backup, and `housekeeping` deletes its
rows older than `UMAMI_KEEP_DAYS` (730).

Only `POST /count` reaches it from the site; `/api/send` and the rest of Umami answer there as any other
address does. Any visitor can send it made-up events, as with every counter on a public page: an event names
its own `ip`, `userAgent` and `timestamp`, which the proxy cannot see into. Bodies stop at 8 KB.

To stop counting with Umami: `SITE_UMAMI=off`, `docker compose up -d proxy`, and optionally
`docker compose stop umami`. Its database stays until dropped by hand. To read what it holds without its
dashboard: `docker compose exec db psql -U postgres -d essenthos_umami`.

### Which sessions are readers

Robots that run a real browser are counted like readers (since 2026-12-02 a headless Chrome on residential
proxies sends tens of thousands of sessions a day). Nothing is dropped: `umami-label.sh` writes on every
session one session property, `traffic`: `person` when the browser said goodbye to a page at least once (the
reading or speed report the site sends on leaving, hiding or closing a page, or a use of search, words,
settings), `robot` for a known robot's fingerprint without a goodbye, `no-exit` when the session's day ended
without one. In the dashboard a filter or saved segment "traffic is person" shows the readers. `--all`
labels every session, `--remove` deletes every label.

Every ten minutes, as deploy:
`(crontab -l; echo "*/10 * * * * /bin/sh /srv/essenthos/deploy/umami-label.sh >> /srv/essenthos/logs/umami-label.log 2>&1") | crontab -`

### The place database

Umami finds a visitor's country and city in GeoLite2-City, the file its image was built with
(`/app/geo/GeoLite2-City.mmdb`); it never updates it, so a long-running image places addresses by an ageing
map. `geo-update.sh` downloads the same redistribution Umami's build uses, checks its published SHA-256 and
that it looks like the City database, and when it differs from the counter's own copies it in and restarts
the counter (a few seconds without counting). A container made again by a deploy starts with its image's
file and the next run puts the newer one back. `geo-update.sh --dry` only says what it would do.

Twice a week, as deploy:
`(crontab -l; echo "20 3 * * 2,5 /bin/sh /srv/essenthos/deploy/geo-update.sh >> /srv/essenthos/logs/geo.log 2>&1") | crontab -`

## Backups

Only `essenthos_app` (accounts, and later what readers write) cannot be rebuilt; the page counts in
`essenthos_umami` are backed up beside it where the counter is on.

- The `backup` service dumps them every night into `/srv/essenthos/backups` and keeps each dump 14 days
  (`BACKUP_KEEP_DAYS`), except while a database's backups fail: then it keeps every dump it has until a
  run succeeds, so an outage never ages out the last good one.
- **Every dump is encrypted as it is written** to the public key in `/srv/essenthos/backup-key/`; the
  private key is never on the server. **Without a key a run writes nothing and fails**, unless `.env`
  says `BACKUP_ALLOW_UNENCRYPTED=yes`.
- A failure is visible: the container turns **unhealthy** once a database's last good dump is older
  than 26 hours (`BACKUP_STALE_HOURS`); `docker compose ps backup` shows it.
- **Off the machine**: `scripts/pull-account-backups.ps1` on the owner's workstation copies the
  encrypted dumps it does not have yet to `E:\Projects\Essenthos\server-backups` (`-Folder` for
  another place), each checked against the server's size and `sha256sum` and refused unless it begins
  as an encrypted file; it keeps what the owner's console keeps (the newest 7 of each database by
  default, none but the newest older than 14 days). The daily `backup` action runs it; the console
  keeps the same folder by the same rule and copies the newest dump of each database into it, on a
  button and once a day while it runs. The
  `backup-offsite` service can copy them to an rclone remote as well.
- A changed `backup.sh` or `backup-offsite.sh` reaches its container only on
  `docker compose up -d --force-recreate backup backup-offsite`.

### Once: the key

On the owner's machine, never on the server:

    gpg --quick-generate-key "Essenthos backups" rsa4096 encr never
    gpg --armor --export "Essenthos backups" > essenthos-backups.asc
    gpg --armor --export-secret-keys "Essenthos backups" > essenthos-backups-SECRET.asc

Keep the secret half and its passphrase on E: and in one more place that is not this PC: without it no
backup can be read by anyone. Then send the **public** half:

    ssh deploy@2.29.125.205 'mkdir -p /srv/essenthos/backup-key'
    scp essenthos-backups.asc deploy@2.29.125.205:/srv/essenthos/backup-key/
    ssh deploy@2.29.125.205 'cd /srv/essenthos/deploy && docker compose up -d --force-recreate backup &&
      docker compose logs --tail 5 backup'

The log says `encrypted` beside each dump. Only one `.asc` belongs in that folder.

### Once: the off-site copy (optional)

Any rclone remote that holds nothing else, with a key that can write, list and delete there only
(Hetzner Object Storage, Backblaze B2, Cloudflare R2, or a host over sftp). Write it into
`/srv/essenthos/rclone/rclone.conf` as `[offsite]`, `chmod 600` it, then in `.env`
`COMPOSE_PROFILES=offsite` and `BACKUP_OFFSITE=offsite:<bucket or folder>/essenthos`, and
`docker compose up -d backup-offsite`. Copies there are removed once 14 days old and gone here; give the
bucket a 15-day lifecycle rule as well. The privacy page promises deleted data is gone from every backup
within six weeks: a copy kept anywhere keeps to that.

### Restoring

On the owner's workstation, never on the server, and never over the live corpus. The newest copy of
`essenthos_app` on E: is decrypted by the owner's gpg, which asks for the key's passphrase itself, and
streamed into a new database in a local container, never written out in the clear:

    pwsh -NoProfile -File scripts/restore-account-backup.ps1                       # into essenthos_app_restored on core-test-db
    pwsh -NoProfile -File scripts/restore-account-backup.ps1 -File <copy>.dump.gpg -Into <name> -Replace
    pwsh -NoProfile -File scripts/restore-account-backup.ps1 -Container essenthos-rehearsal-db-1 -Into essenthos_app -Replace

It restores into `<name>_restoring`, compares every table's rows with the dump's own count, checks that
every table the dump lists is there, that every sequence stands where the dump left it and that the
data-protection keys came back, and only then renames it to `<name>`, replacing an existing one only
with `-Replace`. A failed or short restore is dropped and leaves the previous database as it was.
Ownership and grants are left out: the server's roles are not the workstation's. Restored into the
rehearsal stack's `essenthos_app`, its API signs readers in with their server sessions.

The whole path (backup.sh, the pull from a stand-in server, the restore through Gpg4win with a throwaway
key, sessions and data-protection keys after it) is rehearsed with synthetic accounts by
`avioniq services run core-backup-rehearsal --set root=. --set output=backup-rehearsal`; that does not
replace one restore of a real backup with the owner's key.

## Being told when it breaks

`watch.sh` runs on the host from deploy's crontab every five minutes and writes to a Telegram group
(TSK-1282), in English: the site and `/v1/health/ready`, every container up and healthy, both disks
under 85%, a dump of the accounts in the last 26 hours, ten or more API 5xx in ten minutes (with the
commonest status and routes), readers' browsers reporting crashes or failed calls (bots left out, with
up to three examples: route, browser, message), and the certificate. A problem is told after two runs
in a row, again every six hours while it lasts, and when it is gone. Every day at 7:00 UTC (9:00 Kyiv)
it sends a digest of the day before (TSK-2167): visitors and page views, the top pages, new accounts and
sign-ins, AI search questions, spend and balance, crashes (readers and bots), the API's requests, 5xx and
slowest routes, disks, the release served, the backup's age and the certificate's days left. Counts and
page names only. Its own log is `/srv/essenthos/logs/watch.log`.

Once, by the owner:

1. In Telegram, make a group, make a bot with @BotFather, add the bot to the group and write `/start`
   in it.
2. `ssh deploy@<server>`, `nano /srv/essenthos/deploy/.env`, add `TELEGRAM_BOT_TOKEN=<token>`, save.
3. `sh /srv/essenthos/deploy/watch.sh --hello`: it finds the group, writes `TELEGRAM_CHAT_ID` into
   `.env` and says hello there.

Once, on a new machine: `(crontab -l; echo "*/5 * * * * /bin/sh /srv/essenthos/deploy/watch.sh >>
/srv/essenthos/logs/watch.log 2>&1") | crontab -` as deploy. `watch.sh --dry` checks and prints every
problem and what it would send now, `watch.sh --dry --digest` the digest; neither sends anything or writes
the state in `/srv/essenthos/watch`. `watch.sh --digest` sends the digest at once. A copy elsewhere (say
`/tmp`) finds the `.env` through `WATCH_ENV_FILE=/srv/essenthos/deploy/.env`.

## When more space is needed

The data root is already on a Hetzner Volume (network storage, slower than the local disk, priced per GB):
80 GB, ext4, mounted at `/srv/essenthos` by `/etc/fstab`. **To grow it**: resize it in Hetzner's console,
then grow the file system online:

    ls /dev/disk/by-id/ | grep HC_Volume                       # scsi-0HC_Volume_107312837
    sudo resize2fs /dev/disk/by-id/scsi-0HC_Volume_107312837
    df -h /srv/essenthos

A volume can be grown, never shrunk. Hetzner's server backups do not include it.

On a new machine, or to move to another volume: attach it, format it ext4 (a new, empty volume only), mount
it, stop the stack, copy the data, and mount the volume at `/srv/essenthos` instead.

    ls /dev/disk/by-id/ | grep HC_Volume                       # scsi-0HC_Volume_<id>
    sudo mkfs.ext4 /dev/disk/by-id/scsi-0HC_Volume_<id>        # a new, empty volume only
    sudo mkdir -p /mnt/essenthos && echo '/dev/disk/by-id/scsi-0HC_Volume_<id> /mnt/essenthos ext4 defaults,nofail,discard,noatime 0 2' | sudo tee -a /etc/fstab
    sudo mount -a
    cd /srv/essenthos/deploy && docker compose down
    sudo rsync -aHAX /srv/essenthos/ /mnt/essenthos/           # postgres/ keeps its owner
    # then mount the volume at /srv/essenthos instead (edit fstab), docker compose up -d

**More memory or CPU**: rescaling the machine ("CPU and RAM only" keeps the disk) is a few minutes in the
console; afterwards drop the 4 GB lines from `.env`. An 8 GB x86 machine (CX33) was unavailable on
2026-10-30.

## Optional: Cloudflare in front

Not needed. If ever: SSL/TLS **Full (strict)** with "Always Use HTTPS" off; the records grey until Caddy
has its certificates; Caddy told to trust Cloudflare's ranges and read `CF-Connecting-IP` (global
`servers { trusted_proxies … client_ip_headers … }`, not in the Caddyfile yet), or every reader is one
address to the API's limits and the counter; and the privacy page names Cloudflare.
