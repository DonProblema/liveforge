// Liveforge load test: three kinds of concurrent players hitting a real API (Postgres + Redis).
//
//   browsers  - open the leaderboard, look at it, come back later      (most of the traffic)
//   players   - play full matches: start, play 16-40 s, submit a signed result, check their rank
//   shoppers  - new players who claim their daily reward, open the store, check their wallet and buy (some retry)
//   watchers  - players with the game open on a results screen: a SignalR connection watching the live top (and online)
//
// PROFILE=smoke|load|stress picks how many of each (see PROFILES below): a closed model, players with think time.
// PROFILE=capacity is an open model instead: request rates step up with no think time, to find the knee.
import http from 'k6/http';
import ws from 'k6/ws';
import { check, sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';
import { BASE_URL, Client, newGuest, randomBetween, signResult, uuid } from './lib.js';

const LEADERBOARD = __ENV.LEADERBOARD || 'endless-run';
const MIN_MATCH_SECONDS = 16; // the seeded mode accepts 5 s; kept at 16 so results stay comparable with past runs
const MAX_SCORE_PER_SECOND = 1500; // below the mode's 2000/s plausibility limit

const PROFILES = {
  // CI sanity check: every flow at least once.
  smoke: { browsers: 5, players: 5, shoppers: 2, watchers: 2, rampUp: '10s', hold: '50s', rampDown: '5s' },
  // Sustained realistic load: 1,000 concurrent players.
  load: { browsers: 450, players: 300, shoppers: 50, watchers: 200, rampUp: '1m', hold: '4m', rampDown: '30s' },
  // Same mix, pushed further to find where latency degrades.
  stress: { browsers: 1350, players: 900, shoppers: 150, watchers: 600, rampUp: '3m', hold: '2m', rampDown: '30s' },
  // Throughput steps (see capacityScenarios): latency is expected to break somewhere; that point is the result.
  capacity: { capacity: true },
};

const profileName = __ENV.PROFILE || 'smoke';
const profile = PROFILES[profileName];

// Open model: iterations per second rise in steps; each step holds long enough for a stable percentile.
function steps(rates) {
  return {
    executor: 'ramping-arrival-rate',
    startRate: rates[0],
    timeUnit: '1s',
    preAllocatedVUs: 200,
    maxVUs: 3000,
    stages: rates.flatMap((rate) => [{ duration: '15s', target: rate }, { duration: '45s', target: rate }]),
  };
}

const capacityScenarios = {
  // Reads: the cached top (what every results screen loads) and a player's own rank (always computed).
  top_reads: { ...steps([500, 1000, 2000, 3000, 4500]), exec: 'readTop' },
  rank_reads: { ...steps([100, 250, 500, 750, 1100]), exec: 'readMyRank' },
  // Writes: a new player signs in, opens the wallet and buys: 3 requests and a transaction per iteration.
  purchases: { ...steps([25, 50, 100, 150, 225]), exec: 'buyOnce' },
};

function ramp(target) {
  return {
    executor: 'ramping-vus',
    startVUs: 0,
    stages: [
      { duration: profile.rampUp, target },
      { duration: profile.hold, target },
      { duration: profile.rampDown, target: 0 },
    ],
    gracefulRampDown: '45s', // let players finish the match they are in
  };
}

export const options = {
  scenarios: profile.capacity
    ? capacityScenarios
    : {
        browsers: { ...ramp(profile.browsers), exec: 'browse' },
        players: { ...ramp(profile.players), exec: 'play' },
        shoppers: { ...ramp(profile.shoppers), exec: 'shop' },
        watchers: { ...ramp(profile.watchers), exec: 'watch' },
      },
  // The capacity profile deliberately steps past the knee, so only errors gate it there;
  // latency per step is reported by perf/analyze.py instead.
  thresholds: {
    http_req_failed: ['rate<0.01'],
    checks: ['rate>0.99'],
    ...(profile.capacity ? {} : latencyThresholds()),
    ...(profile.capacity ? {} : { idempotent_replays_ok: ['count>0'] }),
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
  setupTimeout: '1m',
};

function latencyThresholds() {
  return {
    'http_req_duration{name:GET /leaderboards/{key}}': ['p(95)<100'],
    'http_req_duration{name:GET /leaderboards/{key}/me}': ['p(95)<150'],
    'http_req_duration{name:POST /matches}': ['p(95)<200'],
    'http_req_duration{name:POST /matches/{id}/result}': ['p(95)<250'],
    'http_req_duration{name:POST /store/purchases}': ['p(95)<250'],
    'http_req_duration{name:GET /players/me/wallet}': ['p(95)<150'],
    'http_req_duration{name:POST /rewards/daily/claim}': ['p(95)<250'],
    'http_req_duration{name:GET /presence/lobby}': ['p(95)<150'],
    'http_req_duration{name:POST /auth/guest}': ['p(95)<250'],
    ws_connecting: ['p(95)<250'],
    live_top_updates: ['count>0'],
  };
}

const replaysOk = new Counter('idempotent_replays_ok');
const purchasesCompleted = new Counter('purchases_completed');
const dailyClaims = new Counter('daily_rewards_claimed');
const resultsAccepted = new Counter('match_results_accepted');
const personalBests = new Rate('personal_best_rate');
const liveTopUpdates = new Counter('live_top_updates');

export function setup() {
  const res = http.get(`${BASE_URL}/api/v1/leaderboards`);
  if (res.status !== 200) {
    throw new Error(`API not reachable at ${BASE_URL} (status ${res.status})`);
  }
  console.log(`profile=${profileName}`);

  if (!profile.capacity) {
    return {};
  }

  // Ranked players for the rank-read scenario: each plays one real match (the mode's minimum duration applies).
  const ranked = [];
  const matches = [];
  for (let i = 0; i < 50; i++) {
    const client = newGuest();
    matches.push([client, client.post('/api/v1/matches', { leaderboard: LEADERBOARD }, 'setup').json()]);
  }
  sleep(MIN_MATCH_SECONDS);
  for (const [client, match] of matches) {
    const score = Math.floor(Math.random() * 10000);
    client.post(`/api/v1/matches/${match.matchId}/result`, { score, signature: signResult(match, score) }, 'setup');
    ranked.push(client.headers.Authorization);
  }
  return { ranked };
}

export function readTop() {
  const res = http.get(`${BASE_URL}/api/v1/leaderboards/${LEADERBOARD}?top=10`, { tags: { name: 'GET /leaderboards/{key}' } });
  check(res, { 'top: 200': (r) => r.status === 200 });
}

export function readMyRank(data) {
  const authorization = data.ranked[Math.floor(Math.random() * data.ranked.length)];
  const res = http.get(`${BASE_URL}/api/v1/leaderboards/${LEADERBOARD}/me?range=5`, {
    headers: { Authorization: authorization },
    tags: { name: 'GET /leaderboards/{key}/me' },
  });
  check(res, { 'my rank: 200': (r) => r.status === 200 });
}

export function buyOnce() {
  const shopper = newGuest();
  if (!shopper) {
    return;
  }
  check(shopper.get('/api/v1/players/me/wallet', 'GET /players/me/wallet'), { 'wallet: 200': (r) => r.status === 200 });
  const bought = shopper.post('/api/v1/store/purchases', { sku: 'xp-booster-1h' }, 'POST /store/purchases', {
    headers: { 'Idempotency-Key': uuid() },
  });
  if (check(bought, { 'purchase: 201': (r) => r.status === 201 })) {
    purchasesCompleted.add(1);
  }
}

// One client per VU, created on the VU's first iteration: a player stays signed in across matches.
let player = null;

export function browse() {
  const res = http.get(`${BASE_URL}/api/v1/leaderboards/${LEADERBOARD}?top=10`, {
    tags: { name: 'GET /leaderboards/{key}' },
  });
  check(res, { 'top: 200': (r) => r.status === 200 });
  sleep(randomBetween(3, 8));
}

export function play() {
  player = player || newGuest();
  if (!player) {
    sleep(5);
    return;
  }

  const start = player.post('/api/v1/matches', { leaderboard: LEADERBOARD }, 'POST /matches');
  if (!check(start, { 'match: 201': (r) => r.status === 201 })) {
    sleep(5);
    return;
  }
  const match = start.json();

  const playedSeconds = randomBetween(MIN_MATCH_SECONDS, 40);
  sleep(playedSeconds);

  const score = Math.floor(Math.random() * MAX_SCORE_PER_SECOND * playedSeconds);
  const body = { score, signature: signResult(match, score) };
  const submitted = player.post(`/api/v1/matches/${match.matchId}/result`, body, 'POST /matches/{id}/result');
  const accepted = check(submitted, { 'result: 200': (r) => r.status === 200 });
  if (accepted) {
    resultsAccepted.add(1);
    personalBests.add(submitted.json('isPersonalBest'));

    // One in ten clients "times out" and resends: it must get the same answer, not an error.
    if (Math.random() < 0.1) {
      const retry = player.post(`/api/v1/matches/${match.matchId}/result`, body, 'POST /matches/{id}/result (retry)');
      // Same outcome; only the rank is live and may have moved if someone overtook the player meanwhile.
      // Keys are sorted because the objects k6 parses do not keep the response's key order.
      const outcome = (r) => {
        const { rank, ...rest } = r.json();
        return JSON.stringify(rest, Object.keys(rest).sort());
      };
      if (check(retry, { 'result retry: same outcome': (r) => r.status === 200 && outcome(r) === outcome(submitted) })) {
        replaysOk.add(1);
      }
    }
  }

  const me = player.get(`/api/v1/leaderboards/${LEADERBOARD}/me?range=5`, 'GET /leaderboards/{key}/me');
  check(me, { 'my rank: 200': (r) => r.status === 200 });

  sleep(randomBetween(2, 5)); // results screen
}

export function shop() {
  // A new player each time: they spend their welcome coins rather than running out.
  const shopper = newGuest();
  if (!shopper) {
    sleep(5);
    return;
  }

  // The first thing a returning player sees: the daily reward. Some double-tap it; the second tap must pay nothing.
  const daily = shopper.post('/api/v1/rewards/daily/claim', null, 'POST /rewards/daily/claim');
  if (check(daily, { 'daily claim: 200': (r) => r.status === 200 && r.json('reward.claimedNow') === true })) {
    dailyClaims.add(1);
    if (Math.random() < 0.2) {
      const again = shopper.post('/api/v1/rewards/daily/claim', null, 'POST /rewards/daily/claim (replay)');
      if (check(again, {
        'daily claim replay: same reward, not paid': (r) =>
          r.status === 200 && r.headers['Idempotent-Replayed'] === 'true'
          && r.json('reward.rewardId') === daily.json('reward.rewardId'),
      })) {
        replaysOk.add(1);
      }
    }
  }

  const offers = http.get(`${BASE_URL}/api/v1/store/offers`, { tags: { name: 'GET /store/offers' } });
  check(offers, { 'offers: 200': (r) => r.status === 200 });
  const wallet = shopper.get('/api/v1/players/me/wallet', 'GET /players/me/wallet');
  check(wallet, { 'wallet: 200': (r) => r.status === 200 });
  sleep(randomBetween(1, 3));

  for (let i = 0; i < 3; i++) {
    const sku = Math.random() < 0.5 ? 'revive-pack-3' : 'xp-booster-1h';
    const params = {
      headers: { 'Idempotency-Key': uuid() },
      responseCallback: http.expectedStatuses(201),
    };
    const bought = shopper.post('/api/v1/store/purchases', { sku }, 'POST /store/purchases', params);
    if (check(bought, { 'purchase: 201': (r) => r.status === 201 })) {
      purchasesCompleted.add(1);

      if (Math.random() < 0.2) {
        const replay = shopper.post('/api/v1/store/purchases', { sku }, 'POST /store/purchases (replay)', params);
        if (check(replay, {
          'purchase replay: same receipt, not charged': (r) =>
            r.status === 201 && r.headers['Idempotent-Replayed'] === 'true' && r.body === bought.body,
        })) {
          replaysOk.add(1);
        }
      }
    }
    sleep(randomBetween(1, 4));
  }
}

// SignalR's JSON protocol over a raw WebSocket, as any non-.NET client (or a WebGL build) speaks it:
// messages end with a record separator; type 1 = invocation, 3 = completion, 6 = ping.
const RECORD_SEPARATOR = '\x1e';
const WATCH_SECONDS = 60;

export function watch() {
  const viewer = newGuest();
  if (!viewer) {
    sleep(5);
    return;
  }

  const url = `${BASE_URL.replace(/^http/, 'ws')}/hubs/leaderboards?access_token=${encodeURIComponent(viewer.accessToken)}`;
  const send = (socket, message) => socket.send(JSON.stringify(message) + RECORD_SEPARATOR);

  const res = ws.connect(url, { tags: { name: 'WS /hubs/leaderboards' } }, (socket) => {
    socket.on('open', () => socket.send(JSON.stringify({ protocol: 'json', version: 1 }) + RECORD_SEPARATOR));

    socket.on('message', (data) => {
      for (const frame of data.split(RECORD_SEPARATOR)) {
        if (!frame) {
          continue;
        }
        const message = JSON.parse(frame);
        if (message.type === undefined) {
          // Handshake answered: start watching. The reply carries the current top.
          check(message, { 'hub: handshake': (m) => !m.error });
          send(socket, { type: 1, invocationId: '1', target: 'WatchLeaderboard', arguments: [LEADERBOARD] });
        } else if (message.type === 3) {
          check(message, { 'hub: watching': (m) => !m.error && Array.isArray(m.result.entries) });
          // Holding a hub connection makes this player online: the lobby must count them.
          const lobby = viewer.get('/api/v1/presence/lobby', 'GET /presence/lobby');
          check(lobby, { 'presence: online while connected': (r) => r.status === 200 && r.json('onlineCount') >= 1 });
        } else if (message.type === 1 && message.target === 'TopChanged') {
          liveTopUpdates.add(1);
        }
      }
    });

    // The server drops clients it has not heard from in 30 s.
    socket.setInterval(() => send(socket, { type: 6 }), 15000);
    socket.setTimeout(() => socket.close(), WATCH_SECONDS * 1000);
  });

  check(res, { 'hub: connected': (r) => r && r.status === 101 });
}
