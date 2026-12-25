import { WebSocket } from "k6/websockets";
import { Counter } from "k6/metrics";
import exec from "k6/execution";
import { sleep } from "k6";
import { api, customers, minutes } from "./settings.js";
import { tokenOf } from "./sign-in.js";

const messages = new Counter("live_messages");
const lost = new Counter("live_connections_lost");

const END = "\u001e"; // SignalR ends every message with this character
const LIFE = 60_000;
const RETRY = 4_000; // at most, as in the frontend

/** An open page: one SignalR connection for a minute. If it breaks, the next round opens a new one. */
export function live() {
  sleep((Math.random() * RETRY) / 1000);
  const left = exec.scenario.startTime + minutes * 60_000 - Date.now() - 1000;
  if (left <= 0) return;

  const user = customers[exec.vu.idInTest % customers.length];
  const token = encodeURIComponent(tokenOf(user));
  const socket = new WebSocket(
    `${api.replace(/^http/, "ws")}/api/hubs/live?access_token=${token}`,
    null,
    { tags: { name: "/api/hubs/live" } },
  );
  let over = false;
  let ping;
  const end = setTimeout(
    () => {
      over = true;
      socket.close();
    },
    Math.min(LIFE, left),
  );

  socket.onopen = () => {
    socket.send(JSON.stringify({ protocol: "json", version: 1 }) + END);
    ping = setInterval(
      () => socket.send(JSON.stringify({ type: 6 }) + END),
      15_000,
    );
  };
  socket.onmessage = (event) => {
    for (const text of event.data.split(END).filter(Boolean)) {
      const { type, target } = JSON.parse(text);
      if (type === 1) messages.add(1, { target }); // "Ready" or "OrderChanged"
    }
  };
  socket.onclose = () => {
    clearTimeout(end);
    clearInterval(ping);
    if (!over) lost.add(1);
  };
}
