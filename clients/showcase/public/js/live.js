// Keeps the two live connections (ranking and players online) open while somebody is looking, and only then.
// The server sleeps when nobody is connected, so a forgotten tab must not keep it awake.

import { HubConnection } from "./signalr.js";

const HIDDEN_LIMIT_MS = 60_000;
const IDLE_LIMIT_MS = 5 * 60_000;
const RETRY_MS = [1_000, 3_000, 10_000, 30_000];

export class LiveFeed {
  #api;
  #leaderboard;
  #on;
  #hubs = [];
  #wanted = false;
  #generation = 0;
  #retries = 0;
  #pauseTimer;
  #retryTimer;

  /** @param on  { top(page), online(count), overtaken(notification), state("live" | "paused" | "retrying") } */
  constructor(api, leaderboard, on) {
    this.#api = api;
    this.#leaderboard = leaderboard;
    this.#on = on;
  }

  /** Starts, and pauses by itself when the page is hidden or left alone. */
  start() {
    document.addEventListener("visibilitychange", () => (document.hidden ? this.#pauseIn(HIDDEN_LIMIT_MS) : this.#seen()));
    for (const event of ["pointerdown", "keydown", "scroll"]) {
      document.addEventListener(event, () => this.#seen(), { passive: true, capture: true });
    }
    return this.#resume();
  }

  /** New guest, new connections. */
  async restart() {
    this.#disconnect();
    await this.#resume();
  }

  #seen() {
    this.#pauseIn(IDLE_LIMIT_MS);
    if (!this.#wanted) {
      this.#resume();
    }
  }

  #pauseIn(ms) {
    clearTimeout(this.#pauseTimer);
    this.#pauseTimer = setTimeout(() => {
      this.#disconnect();
      this.#on.state("paused");
    }, ms);
  }

  async #resume() {
    this.#wanted = true;
    this.#pauseIn(document.hidden ? HIDDEN_LIMIT_MS : IDLE_LIMIT_MS);
    await this.#connect();
  }

  #disconnect() {
    this.#wanted = false;
    this.#generation++;
    clearTimeout(this.#retryTimer);
    this.#hubs.forEach((hub) => hub.close());
    this.#hubs = [];
  }

  async #connect() {
    const generation = ++this.#generation;
    const isCurrent = () => generation === this.#generation;
    const lost = () => {
      if (isCurrent()) {
        this.#retry();
      }
    };
    const rankings = new HubConnection({
      handlers: { TopChanged: this.#on.top, Overtaken: this.#on.overtaken },
      onClose: lost,
    });
    const lobby = new HubConnection({ handlers: { OnlineCountChanged: this.#on.online }, onClose: lost });
    this.#hubs = [rankings, lobby];

    try {
      await Promise.all([
        rankings.open(this.#api.hubUrl("leaderboards"), this.#api.accessToken),
        lobby.open(this.#api.hubUrl("lobby"), this.#api.accessToken),
      ]);
      const [page, { onlineCount }] = await Promise.all([
        rankings.invoke("WatchLeaderboard", this.#leaderboard),
        lobby.invoke("GetLobby", 1),
      ]);
      if (isCurrent()) {
        this.#retries = 0;
        this.#on.top(page);
        this.#on.online(onlineCount);
        this.#on.state("live");
      }
    } catch {
      lost();
    }
    if (!isCurrent()) {
      rankings.close();
      lobby.close();
    }
  }

  #retry() {
    this.#generation++;
    this.#hubs.forEach((hub) => hub.close());
    this.#on.state("retrying");
    const delay = RETRY_MS[Math.min(this.#retries++, RETRY_MS.length - 1)];
    this.#retryTimer = setTimeout(async () => {
      try {
        await this.#api.signIn(); // The token may be what expired.
        await this.#connect();
      } catch {
        if (this.#wanted) {
          this.#retry();
        }
      }
    }, delay);
  }
}
