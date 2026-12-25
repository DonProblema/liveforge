import assert from "node:assert/strict";
import { afterEach, beforeEach, test } from "node:test";
import { HubConnection, decode, encode } from "../public/js/signalr.js";

class FakeSocket extends EventTarget {
  static last;
  sent = [];
  constructor(url) {
    super();
    this.url = url;
    FakeSocket.last = this;
    queueMicrotask(() => this.dispatchEvent(new Event("open")));
  }
  send(data) { this.sent.push(...decode(data)); }
  close() { this.dispatchEvent(new Event("close")); }
  receive(...messages) { this.dispatchEvent(new MessageEvent("message", { data: messages.map(encode).join("") })); }
}

const realSocket = globalThis.WebSocket;
beforeEach(() => { globalThis.WebSocket = FakeSocket; });
afterEach(() => { globalThis.WebSocket = realSocket; });

async function connected(options = {}) {
  const hub = new HubConnection(options);
  const opening = hub.open("https://api.test/hubs/lobby", "a+token");
  const socket = FakeSocket.last;
  await Promise.resolve();
  socket.receive({});
  await opening;
  return { hub, socket };
}

test("opens over a WebSocket with the token in the query and shakes hands in JSON", async () => {
  const { hub, socket } = await connected();

  assert.equal(socket.url, "wss://api.test/hubs/lobby?access_token=a%2Btoken");
  assert.deepEqual(socket.sent, [{ protocol: "json", version: 1 }]);
  hub.close();
});

test("a frame can carry several messages, and each reaches its handler", async () => {
  const counts = [];
  const { hub, socket } = await connected({ handlers: { OnlineCountChanged: (count) => counts.push(count) } });

  socket.receive({ type: 1, target: "OnlineCountChanged", arguments: [3] }, { type: 6 }, { type: 1, target: "OnlineCountChanged", arguments: [4] }, { type: 1, target: "Unknown", arguments: [] });

  assert.deepEqual(counts, [3, 4]);
  hub.close();
});

test("answers are matched to calls, whatever order they arrive in", async () => {
  const { hub, socket } = await connected();
  const first = hub.invoke("GetLobby", 1);
  const second = hub.invoke("WatchLeaderboard", "nope");

  socket.receive({ type: 3, invocationId: "2", error: "leaderboards.not_found" }, { type: 3, invocationId: "1", result: { onlineCount: 7 } });

  assert.deepEqual(await first, { onlineCount: 7 });
  await assert.rejects(second, /leaderboards.not_found/);
  hub.close();
});

test("a dropped connection is reported once and fails what was pending; closing on purpose is not a drop", async () => {
  let drops = 0;
  const dropped = await connected({ onClose: () => drops++ });
  const pending = dropped.hub.invoke("GetLobby", 1);
  dropped.socket.close();
  await assert.rejects(pending, /closed/);
  assert.equal(drops, 1);

  const closed = await connected({ onClose: () => drops++ });
  closed.hub.close();
  assert.equal(drops, 1);
});

test("a refused connection rejects", async () => {
  const hub = new HubConnection({});
  const opening = hub.open("https://api.test/hubs/lobby", "expired");
  FakeSocket.last.close();

  await assert.rejects(opening, /could not be opened/);
});
