import { LiveforgeApi, Refused } from "./api.js";
import { balance, cheat, explain, format, payTwice, playRun } from "./attempts.js";
import { API_URL, LEADERBOARD } from "./config.js";
import { LiveFeed } from "./live.js";

const WAKE_LIMIT_MS = 3 * 60_000;
const WAKE_ATTEMPT_MS = 30_000;
const WAKE_NOTICE_MS = 1_500;
const ATTEMPTS_KEPT = 8;
const LATE_NEWS_MS = 4_000;

const byId = (id) => document.getElementById(id);
const buttons = [...document.querySelectorAll(".start"), byId("new-guest")];
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

let me = { rank: null, score: null, name: null };
let lastTop = null;
let attempt = null;
let attemptEndedAt = 0; // 0 while one is running

const api = new LiveforgeApi({ baseUrl: API_URL, storage: safeStorage(), onExchange: logExchange });
const live = new LiveFeed(api, LEADERBOARD, {
  top: showTop,
  online: (count) => { byId("fact-online").textContent = format(count); },
  overtaken: ({ yourRank, by }) => {
    byId("board-news").textContent = `${by.displayName} just passed you with ${format(by.score)}. You are number ${yourRank} now.`;
    me.rank = yourRank;
    logPush("Overtaken", `Sent only to you: ${by.displayName} moved ahead.`);
  },
  state: (state) => setStatus("up", {
    live: "The server is up and connected to this page",
    paused: "Live updates are paused so the server can sleep. Touch the page to go on.",
    retrying: "The live connection dropped. Connecting again",
  }[state]),
});

const lanes = {
  run: { element: byId("lane-run"), title: "Play a run", start: startRun },
  cheat: { element: byId("lane-cheat"), title: "Try to cheat", start: () => cheat(api) },
  pay: { element: byId("lane-pay"), title: "Pay twice", start: () => payTwice(api, { onBalance: showCoins }) },
};

for (const button of document.querySelectorAll(".start")) {
  button.addEventListener("click", () => race(lanes[button.dataset.action]));
}
byId("new-guest").addEventListener("click", startOver);
byId("status-action").addEventListener("click", begin);

begin();

/** Waits for the server, however long it takes to wake up, then signs in and opens the lanes. */
async function begin() {
  setStatus("waking", "Looking for the server");
  if (!(await wakeServer())) {
    setStatus("down", "The server is not answering. The design notes below still explain how it works.", "Try again");
    return;
  }
  try {
    openAttempt("Arriving");
    await signIn();
    attemptEndedAt = Date.now();
    setBusy(false);
    setStatus("up", "The server is up. Connecting live updates");
    await live.start();
  } catch (error) {
    setStatus("down", describe(error), "Try again");
  }
}

async function wakeServer() {
  const deadline = Date.now() + WAKE_LIMIT_MS;
  const notice = setTimeout(
    () => setStatus("waking", "Waking the server up. It sleeps while nobody is here, and needs up to a minute. Meanwhile, you can read below how it is built."),
    WAKE_NOTICE_MS);
  try {
    while (Date.now() < deadline) {
      if (await api.isAwake(WAKE_ATTEMPT_MS)) {
        return true;
      }
      await sleep(2_000);
    }
    return false;
  } finally {
    clearTimeout(notice);
  }
}

async function signIn() {
  await api.signIn();
  const profile = await api.get("/api/v1/players/me", "Who the server says you are.");
  me = { rank: null, score: null, name: profile.body?.displayName ?? "a guest" };
  byId("fact-player").textContent = me.name;
  const wallet = await balance(api, "Every new guest starts with some coins.");
  if (wallet.ok) {
    showCoins(wallet.coins);
  }
  await refreshMyRank("Your place in the ranking. A guest who has not played yet has none.");
}

async function startOver() {
  setBusy(true);
  openAttempt("New guest");
  try {
    api.forgetGuest();
    await signIn();
    byId("board-news").textContent = "";
    Object.values(lanes).forEach(({ element }) => resetLane(element));
    await live.restart();
  } catch (error) {
    byId("board-news").textContent = describe(error);
  }
  attemptEndedAt = Date.now();
  setBusy(false);
}

async function race({ element, title, start }) {
  setBusy(true);
  resetLane(element);
  openAttempt(title);
  const outcome = element.querySelector(".outcome");
  outcome.textContent = "On its way.";
  try {
    const { verdict, text, replayed } = await start(element);
    element.classList.add("dash");
    moveRunner(element, verdict === "accepted" ? 1 : 0.86);
    element.classList.toggle("is-accepted", verdict === "accepted");
    element.classList.toggle("is-refused", verdict !== "accepted");
    element.classList.toggle("is-replayed", replayed === true);
    outcome.textContent = text;
  } catch (error) {
    element.classList.add("is-refused");
    outcome.textContent = describe(error);
  }
  attemptEndedAt = Date.now();
  setBusy(false);
}

async function startRun(element) {
  const runner = element.querySelector(".runner");
  const result = await playRun(api, {
    onProgress: (fraction, score) => {
      moveRunner(element, fraction * 0.94);
      runner.textContent = format(score);
    },
  });
  if (result.verdict === "accepted") {
    byId("board-news").textContent = "";
    await refreshMyRank("Where that leaves you.");
  }
  return result;
}

async function refreshMyRank(note) {
  const standing = await api.get(`/api/v1/leaderboards/${LEADERBOARD}/me?range=1`, note);
  if (standing.ok) {
    me.rank = standing.body.player.rank;
    me.score = standing.body.player.score;
  }
  if (lastTop) {
    renderBoard();
  }
}

// ---- What the page shows -------------------------------------------------------------------------------------------

function showTop(page) {
  const isNews = lastTop && JSON.stringify(lastTop.entries) !== JSON.stringify(page.entries);
  lastTop = page;
  const mine = page.entries.find((row) => row.playerId === api.playerId);
  if (mine) {
    me.rank = mine.rank;
    me.score = mine.score;
  }
  renderBoard();
  if (isNews && (attemptEndedAt === 0 || Date.now() - attemptEndedAt < LATE_NEWS_MS)) {
    logPush("TopChanged", "Nobody asked for this one: the server pushed the new ranking to everyone watching.");
  }
}

function renderBoard() {
  const rows = lastTop.entries.map((row) => boardRow(row.rank, row.displayName, row.score, row.playerId === api.playerId));
  if (rows.length === 0) {
    const cell = make("td", "empty", "Nobody has played this season yet. The first run takes first place.");
    cell.colSpan = 3;
    rows.push(make("tr", "", cell));
  } else if (me.rank && !lastTop.entries.some((row) => row.playerId === api.playerId)) {
    rows.push(boardRow(me.rank, me.name, me.score, true));
  }
  byId("board").replaceChildren(...rows);
}

function boardRow(rank, name, score, isMe) {
  return make("tr", isMe ? "you" : "", make("td", "", format(rank)), make("td", "", isMe ? `${name} (you)` : name), make("td", "", format(score)));
}

function showCoins(coins) {
  byId("fact-coins").textContent = format(coins);
}

function setStatus(state, text, action) {
  byId("status").dataset.state = state;
  if (byId("status-text").textContent !== text) {
    byId("status-text").textContent = text;
  }
  byId("status-action").hidden = !action;
  byId("status-action").textContent = action ?? "";
}

function setBusy(busy) {
  buttons.forEach((button) => { button.disabled = busy; });
}

function resetLane(element) {
  element.classList.remove("dash", "is-accepted", "is-refused", "is-replayed");
  element.querySelector(".runner").textContent = "";
  moveRunner(element, 0);
}

function moveRunner(element, fraction) {
  element.querySelector(".strip").style.setProperty("--at", fraction);
}

/** Groups the requests of one click. The newest group goes on top; inside it, requests read in order. */
function openAttempt(title) {
  byId("log-empty")?.remove();
  attempt = make("ol");
  attemptEndedAt = 0;
  const log = byId("log");
  log.prepend(make("article", "attempt", make("h3", "", title), attempt));
  log.scrollTop = 0;
  while (log.children.length > ATTEMPTS_KEPT) {
    log.lastElementChild.remove();
  }
}

function logExchange({ method, path, status, ok, code, replayed, ms, note }) {
  const result = replayed ? `${status} replayed` : code ? `${status} ${code}` : String(status);
  const colour = ok ? "yes" : code === "leaderboards.player_not_ranked" ? "" : "no"; // Not having played is no refusal.
  attempt.append(make("li", `exchange ${colour}`,
    make("div", "exchange-head",
      make("span", "exchange-path", `${method} ${path.replace("/api/v1", "").replace(/[0-9a-f]{8}-[0-9a-f-]{27}/, "{id}")}`),
      make("span", "", make("span", "exchange-status", result), make("span", "exchange-ms", ` ${format(ms)} ms`))),
    make("p", "exchange-note", note)));
}

function logPush(message, note) {
  attempt.append(make("li", "exchange",
    make("div", "exchange-head", make("span", "exchange-path", message), make("span", "exchange-ms", "pushed by the server")),
    make("p", "exchange-note", note)));
}

// Text only ever goes in as text: player names come from other people.
function make(tag, className = "", ...children) {
  const element = document.createElement(tag);
  if (className) {
    element.className = className;
  }
  element.append(...children);
  return element;
}

function describe(error) {
  return error instanceof Refused
    ? explain(error.exchange)
    : "The request never got an answer. Check your connection and try again.";
}

/** Private windows can refuse storage: the guest then lasts as long as the page. */
function safeStorage() {
  try {
    localStorage.setItem("liveforge.probe", "1");
    localStorage.removeItem("liveforge.probe");
    return localStorage;
  } catch {
    const values = new Map();
    return {
      getItem: (key) => values.get(key) ?? null,
      setItem: (key, value) => values.set(key, value),
      removeItem: (key) => values.delete(key),
    };
  }
}
