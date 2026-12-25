import type { HubConnection } from "@microsoft/signalr";
import { ref } from "vue";
import type { OrderStatus } from "./api/schema";

/** A hint of the API to read the order again. */
export interface OrderChanged {
  orderId: string;
  status: OrderStatus;
}

/** The server tells every change from now on. Without it the pages ask the API by themselves. */
export const connected = ref(false);

const readyListeners = new Set<() => void>();
const changeListeners = new Set<(change: OrderChanged) => void>();

export function onLive(
  ready: () => void,
  changed: (change: OrderChanged) => void,
) {
  readyListeners.add(ready);
  changeListeners.add(changed);
  return () => {
    readyListeners.delete(ready);
    changeListeners.delete(changed);
  };
}

/**
 * Milliseconds until the next try: somewhere in 4 seconds, then 8, 16, and at most 30. When a pod
 * goes away, all its browsers lose their connection at once; the chance spreads them.
 */
export const retryDelay = (attempt: number, random = Math.random()) =>
  random * Math.min(30_000, 4_000 * 2 ** attempt);

/** Keeps one connection open until the answer is called. */
export function startLive(token: () => string | undefined) {
  let stopped = false;
  let attempt = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let connection: HubConnection | undefined;

  // SignalR's own reconnect gives up when the server could not finish the start, so this is ours.
  function again() {
    connected.value = false;
    if (!stopped) {
      timer = setTimeout(() => void open(), retryDelay(attempt++));
    }
  }

  async function open() {
    try {
      // Only for people who are signed in; the start page does not wait for it.
      const { HttpTransportType, HubConnectionBuilder, LogLevel } =
        await import("@microsoft/signalr");
      const current = new HubConnectionBuilder()
        .withUrl("/api/hubs/live", {
          // One request, one pod: the other transports would need sticky sessions.
          transport: HttpTransportType.WebSockets,
          skipNegotiation: true,
          accessTokenFactory: () => token() ?? "",
        })
        .configureLogging(LogLevel.None) // a lost connection is normal here
        .build();
      current.on("Ready", () => {
        attempt = 0;
        connected.value = true;
        readyListeners.forEach((listener) => {
          listener();
        });
      });
      current.on("OrderChanged", (change: OrderChanged) => {
        changeListeners.forEach((listener) => {
          listener(change);
        });
      });
      current.onclose(again);
      connection = current;
      await current.start();
      await stopIfWanted();
    } catch {
      again();
    }
  }

  async function stopIfWanted() {
    if (stopped) {
      await connection?.stop();
    }
  }

  void open();
  return () => {
    stopped = true;
    connected.value = false;
    clearTimeout(timer);
    void stopIfWanted();
  };
}
