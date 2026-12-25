import http from "k6/http";
import { check, sleep } from "k6";
import { api } from "./settings.js";

/** Only the fields that everybody may see. "name" keeps the ids out of the statistics. */
export function openRestaurants() {
  const response = http.get(`${api}/api/restaurants`, {
    tags: { name: "/api/restaurants" },
  });
  return check(response, { "the restaurants are there": is(200) })
    ? response.json().filter((restaurant) => restaurant.open)
    : [];
}

export function dishesOf(restaurant) {
  const response = http.get(`${api}/api/restaurants/${restaurant.id}/menu`, {
    tags: { name: "/api/restaurants/{id}/menu" },
  });
  return check(response, { "the menu is there": is(200) })
    ? response
        .json("categories")
        .flatMap((category) => category.dishes)
        .filter((dish) => dish.available)
    : [];
}

/** A visitor who is not signed in: the list, then one or two menus. */
export function browse() {
  const restaurants = openRestaurants();
  for (let i = 0; i < 2 && restaurants.length > 0; i++) {
    sleep(0.5 + Math.random());
    dishesOf(any(restaurants));
  }
}

export const any = (items) => items[Math.floor(Math.random() * items.length)];

export function is(...statuses) {
  return (response) => statuses.includes(response.status);
}
