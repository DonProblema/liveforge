// The HTTP calls this page makes. Every one is reported to `onExchange`, which is what the request log shows.

const GUEST_KEY = "liveforge.guest";

/** What came back from one request. `code` is the server's stable error code, when it refused. */
export class Exchange {
  constructor({ method, path, status, body, headers, ms, note }) {
    Object.assign(this, { method, path, status, body, ms, note });
    this.ok = status >= 200 && status < 300;
    this.code = this.ok ? null : (body?.code ?? null);
    this.replayed = headers.get("Idempotent-Replayed") === "true";
    this.retryAfter = Number(headers.get("Retry-After")) || null;
  }
}

/** The server refused a request this page needed to go on. */
export class Refused extends Error {
  constructor(exchange) {
    super(exchange.body?.detail ?? exchange.body?.title ?? `The server answered ${exchange.status}.`);
    this.exchange = exchange;
  }
}

export class LiveforgeApi {
  #baseUrl;
  #storage;
  #onExchange;
  #accessToken = null;
  playerId = null;

  constructor({ baseUrl, storage, onExchange = () => {} }) {
    this.#baseUrl = baseUrl;
    this.#storage = storage;
    this.#onExchange = onExchange;
  }

  get accessToken() {
    return this.#accessToken;
  }

  hubUrl(name) {
    return `${this.#baseUrl}/hubs/${name}`;
  }

  async isAwake(timeoutMs) {
    try {
      const response = await fetch(`${this.#baseUrl}/alive`, { cache: "no-store", signal: AbortSignal.timeout(timeoutMs) });
      return response.ok;
    } catch {
      return false;
    }
  }

  /** The same guest on every visit: the device id says who, and the secret from the first sign-in proves it. */
  async signIn() {
    const saved = this.#readGuest();
    let exchange = await this.#signInAs(saved ?? { deviceId: crypto.randomUUID() }, saved ? "Welcome back: same guest as last time." : "A guest account, created on the spot.");
    if (saved && exchange.status === 401) {
      exchange = await this.#signInAs({ deviceId: crypto.randomUUID() }, "The server does not know that guest any more, so here is a new one.");
    }
    if (!exchange.ok) {
      throw new Refused(exchange);
    }
  }

  forgetGuest() {
    this.#storage.removeItem(GUEST_KEY);
    this.#accessToken = null;
    this.playerId = null;
  }

  get(path, note) {
    return this.#send("GET", path, { note });
  }

  post(path, body, note, headers) {
    return this.#send("POST", path, { body, note, headers });
  }

  async #signInAs(guest, note) {
    const exchange = await this.#request("POST", "/api/v1/auth/guest", { body: guest, note });
    if (exchange.ok) {
      this.#accessToken = exchange.body.tokens.accessToken;
      this.playerId = exchange.body.tokens.playerId;
      this.#storage.setItem(GUEST_KEY, JSON.stringify({ deviceId: guest.deviceId, deviceSecret: exchange.body.deviceSecret ?? guest.deviceSecret }));
    }
    return exchange;
  }

  #readGuest() {
    try {
      const guest = JSON.parse(this.#storage.getItem(GUEST_KEY));
      return guest?.deviceId && guest.deviceSecret ? guest : null;
    } catch {
      return null;
    }
  }

  // Access tokens are short-lived. An expired one is replaced once; anything else is the caller's to explain.
  async #send(method, path, options) {
    const exchange = await this.#request(method, path, options);
    if (exchange.status !== 401) {
      return exchange;
    }
    await this.signIn();
    return this.#request(method, path, options);
  }

  async #request(method, path, { body, note, headers = {} }) {
    const startedAt = performance.now();
    const response = await fetch(this.#baseUrl + path, {
      method,
      headers: {
        ...(body ? { "Content-Type": "application/json" } : {}),
        ...(this.#accessToken ? { Authorization: `Bearer ${this.#accessToken}` } : {}),
        ...headers,
      },
      body: body ? JSON.stringify(body) : undefined,
      signal: AbortSignal.timeout(30_000),
    });
    const text = await response.text();
    const exchange = new Exchange({
      method,
      path,
      status: response.status,
      body: parse(text),
      headers: response.headers,
      ms: Math.round(performance.now() - startedAt),
      note,
    });
    this.#onExchange(exchange);
    return exchange;
  }
}

function parse(text) {
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}
