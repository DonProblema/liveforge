#!/usr/bin/env bash
# Runs a load test against a production-like local stack.
#   perf/run.sh [smoke|load|stress|capacity]   (default: smoke)
# Requires: Linux (host networking), .NET 10 SDK, Docker with compose, k6, openssl, python3.
set -euo pipefail

PROFILE="${1:-smoke}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/perf/.out"
RESULTS="$ROOT/perf/results"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
COMPOSE=(docker compose -f "$ROOT/perf/docker-compose.yml")
mkdir -p "$OUT" "$RESULTS"

echo "==> Building the API image (Release, chiseled) and the migrations bundle"
dotnet publish "$ROOT/src/Liveforge.Api" -c Release -p:ContainerImageTag=perf /t:PublishContainer -v quiet -nologo
dotnet ef migrations bundle --project "$ROOT/src/Liveforge.Infrastructure" \
  --startup-project "$ROOT/src/Liveforge.Infrastructure" -o "$OUT/efbundle" --force > /dev/null

echo "==> Starting Postgres and Redis (fresh volumes)"
export SIGNING_KEY_PEM="$(openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 2>/dev/null)"
"${COMPOSE[@]}" down -v --remove-orphans > /dev/null 2>&1 || true
"${COMPOSE[@]}" up -d --wait postgres redis

echo "==> Applying migrations (a deploy step, not done by API instances in production)"
"$OUT/efbundle" --connection "Host=localhost;Port=55432;Database=liveforge;Username=postgres;Password=perf"

echo "==> Starting the API"
"${COMPOSE[@]}" up -d api
for _ in $(seq 1 60); do
  curl -fs http://localhost:8080/health > /dev/null && break
  sleep 1
done
curl -fs http://localhost:8080/health > /dev/null || { "${COMPOSE[@]}" logs api; exit 1; }

echo "==> Running k6 (profile: $PROFILE)"
export K6_NO_USAGE_REPORT=true
# Every 10 s: CPU and memory per container, and how busy the whole host is (k6 runs on it too).
( read -r _ u n s i rest < /proc/stat; prev_busy=$((u + n + s)); prev_total=$((u + n + s + i))
  while true; do
    docker stats --no-stream --format '{{.Name}},{{.CPUPerc}},{{.MemUsage}}' | grep '^liveforge-perf' | sed "s/^/$(date -u +%H:%M:%S),/"
    read -r _ u n s i rest < /proc/stat; busy=$((u + n + s)); total=$((u + n + s + i))
    echo "$(date -u +%H:%M:%S),host,$(( 100 * (busy - prev_busy) / (total - prev_total + 1) ))%,-"
    prev_busy=$busy; prev_total=$total
    sleep 10
  done ) > "$RESULTS/$PROFILE-$STAMP.stats.csv" 2>/dev/null &
STATS_PID=$!
trap 'kill $STATS_PID 2>/dev/null || true' EXIT
set +e
k6 run --quiet -e PROFILE="$PROFILE" \
  --summary-export "$RESULTS/$PROFILE-$STAMP.json" \
  --out csv="$OUT/$PROFILE-$STAMP.csv.gz" \
  "$ROOT/perf/k6/liveforge.js" | tee "$RESULTS/$PROFILE-$STAMP.txt"
K6_EXIT=${PIPESTATUS[0]}
set -e

echo "==> Consistency checks"
set +e
"${COMPOSE[@]}" exec -T postgres psql -U postgres -d liveforge -p 55432 -q -v ON_ERROR_STOP=1 -f - \
  < "$ROOT/perf/verify.sql" 2>&1 | tee -a "$RESULTS/$PROFILE-$STAMP.txt"
VERIFY_EXIT=${PIPESTATUS[0]}
set -e

echo "==> Presence check: every client has disconnected, so nobody may still be online"
PRESENCE_EXIT=1
for _ in $(seq 1 15); do
  ONLINE=$("${COMPOSE[@]}" exec -T redis redis-cli -p 56379 ZCOUNT 'lf:{presence}:online' "($(date +%s%3N)" +inf | tr -d '\r')
  if [[ "$ONLINE" == "0" ]]; then PRESENCE_EXIT=0; break; fi
  sleep 1
done
echo "players still online: $ONLINE" | tee -a "$RESULTS/$PROFILE-$STAMP.txt"

kill "$STATS_PID" 2>/dev/null || true
if [[ "$PROFILE" == "capacity" ]]; then
  echo "==> Latency per load step"
  python3 "$ROOT/perf/analyze.py" "$OUT/$PROFILE-$STAMP.csv.gz" | tee -a "$RESULTS/$PROFILE-$STAMP.txt"
fi

echo "==> Peak CPU during the run (containers: 100% = one core of $(nproc); host: % of all cores)"
awk -F, '{ gsub("%", "", $3); if ($3 + 0 > peak[$2]) peak[$2] = $3 + 0 }
  END { for (c in peak) printf "%-28s %6.1f%%\n", c, peak[c] }' "$RESULTS/$PROFILE-$STAMP.stats.csv" | tee -a "$RESULTS/$PROFILE-$STAMP.txt"

if [[ "${KEEP_STACK:-0}" != "1" ]]; then
  "${COMPOSE[@]}" down -v > /dev/null 2>&1
fi

if [[ "$PRESENCE_EXIT" != "0" ]]; then
  echo "==> Presence check FAILED: players left online after disconnecting" >&2
  exit 3
fi

if [[ "$VERIFY_EXIT" != "0" ]]; then
  echo "==> Consistency checks FAILED" >&2
  exit 3
fi
exit "$K6_EXIT"
