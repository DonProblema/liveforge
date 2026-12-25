// The part of SignalR's JSON protocol this page needs: call a hub method, receive its messages, stay alive.
// Written out instead of loading the official client so that the page has no dependencies and no build step.

const SEPARATOR = "\u001e";
const INVOCATION = 1;
const COMPLETION = 3;
const PING = 6;
const CLOSE = 7;
const PING_EVERY_MS = 15_000;

export const encode = (message) => JSON.stringify(message) + SEPARATOR;

export const decode = (frame) => frame.split(SEPARATOR).filter(Boolean).map((part) => JSON.parse(part));

export class HubConnection {
  #socket;
  #pingTimer;
  #nextId = 0;
  #calls = new Map();
  #handlers;
  #onClose;

  /** @param handlers  hub message name → function called with its arguments
   *  @param onClose   called once if the connection drops; not called after close() */
  constructor({ handlers = {}, onClose = () => {} }) {
    this.#handlers = handlers;
    this.#onClose = onClose;
  }

  /** Browsers cannot set headers on a WebSocket, so the token travels in the query string (as every SignalR client does). */
  open(hubUrl, accessToken) {
    const url = `${hubUrl.replace(/^http/, "ws")}?access_token=${encodeURIComponent(accessToken)}`;
    return new Promise((resolve, reject) => {
      const socket = new WebSocket(url);
      this.#socket = socket;
      let ready = false;

      socket.addEventListener("open", () => socket.send(encode({ protocol: "json", version: 1 })));
      socket.addEventListener("message", ({ data }) => {
        for (const message of decode(data)) {
          if (ready) {
            this.#receive(message);
          } else if (message.error) {
            reject(new Error(message.error));
            socket.close();
          } else {
            ready = true;
            this.#pingTimer = setInterval(() => socket.send(encode({ type: PING })), PING_EVERY_MS);
            resolve();
          }
        }
      });
      socket.addEventListener("close", () => {
        this.#stop(new Error("The live connection closed."));
        if (ready && this.#socket === socket) {
          this.#socket = null;
          this.#onClose();
        }
        reject(new Error("The live connection could not be opened."));
      });
    });
  }

  invoke(target, ...args) {
    const invocationId = String(++this.#nextId);
    return new Promise((resolve, reject) => {
      this.#calls.set(invocationId, { resolve, reject });
      this.#socket.send(encode({ type: INVOCATION, invocationId, target, arguments: args }));
    });
  }

  close() {
    const socket = this.#socket;
    this.#socket = null;
    socket?.close();
  }

  #receive(message) {
    if (message.type === INVOCATION) {
      this.#handlers[message.target]?.(...message.arguments);
    } else if (message.type === COMPLETION) {
      const call = this.#calls.get(message.invocationId);
      this.#calls.delete(message.invocationId);
      if (message.error) {
        call?.reject(new Error(message.error));
      } else {
        call?.resolve(message.result);
      }
    } else if (message.type === CLOSE) {
      this.#socket?.close();
    }
  }

  #stop(reason) {
    clearInterval(this.#pingTimer);
    for (const call of this.#calls.values()) {
      call.reject(reason);
    }
    this.#calls.clear();
  }
}
