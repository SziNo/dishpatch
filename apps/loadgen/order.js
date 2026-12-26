import http from "k6/http";
import { check, sleep } from "k6";
import exec from "k6/execution";
import { Counter } from "k6/metrics";
import { any, dishesOf, is, openRestaurants } from "./browse.js";
import { api, favourite, profile, quiet } from "./settings.js";
import { tokenOf } from "./sign-in.js";

const placed = new Counter("orders_placed");
const failed = new Counter("orders_failed");

/** A signed-in customer: chooses, fills the cart, pays, looks at the order. */
export function order() {
  const pause = profile.pause * quiet(exec.scenario.startTime);
  sleep(pause * (0.5 + Math.random()));
  const request = as(tokenOf(__ENV.CUSTOMER));
  const dish = choose();
  if (!dish) {
    failed.add(1, { reason: "nothing to choose from" });
    return;
  }

  request("DELETE", "/api/cart"); // what an earlier try may have left there
  const cart = request(
    "PUT",
    `/api/cart/items/${dish}`,
    { quantity: 1 + Math.floor(Math.random() * 3) },
    "/api/cart/items/{dishId}",
  );
  if (!check(cart, { "the dish is in the cart": is(200) })) {
    failed.add(1, { reason: "cart" });
    return;
  }

  const declined = Math.random() < 0.02; // a few cards are always refused
  const answer = request("POST", "/api/orders", {
    checkoutId: uuid(),
    expectedTotalCents: cart.json("totalCents"),
    deliveryAddress: "Example Street 1",
    note: "",
    card: declined ? "Declined" : "Valid",
  });
  if (declined) {
    check(answer, { "a refused card is told": is(402) });
    return;
  }

  if (!check(answer, { "the order is placed": is(201) })) {
    failed.add(1, { reason: `status ${answer.status}` });
    return;
  }

  placed.add(1);
  const path = `/api/orders/${answer.json("id")}`;
  sleep(1);
  check(request("GET", path, null, "/api/orders/{id}"), {
    "the order can be seen": is(200),
  });
}

function choose() {
  const restaurants = openRestaurants();
  const dishes = restaurants.length > 0 ? dishesOf(any(restaurants)) : [];
  return favourite && Math.random() < 0.2
    ? favourite
    : dishes.length > 0 && any(dishes).id;
}

function as(token) {
  return (method, path, body = null, name = path) =>
    http.request(method, `${api}${path}`, body && JSON.stringify(body), {
      headers: {
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
      },
      tags: { name },
    });
}

/** Not a secret: it only has to be new. */
const uuid = () =>
  "xxxxxxxx-xxxx-4xxx-8xxx-xxxxxxxxxxxx".replace(/x/g, () =>
    Math.floor(Math.random() * 16).toString(16),
  );
