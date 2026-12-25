import { expect, type Page } from "@playwright/test";

/** What the browser complains about: a page that breaks the CSP, or a script error. */
export function complaints(page: Page) {
  const found: string[] = [];
  page.on("pageerror", (error) => found.push(error.message));
  page.on("console", (message) => {
    if (
      message.type() === "error" &&
      !message.text().startsWith("Failed to load resource")
    ) {
      found.push(message.text());
    }
  });
  return found;
}

/** At Keycloak's form. */
export async function signIn(page: Page, user: string) {
  await page.getByLabel("Username or email").fill(user);
  await page.getByLabel("Password", { exact: true }).fill("dishpatch");
  await page.getByRole("button", { name: "Sign In" }).click();
}

export async function openRestaurant(page: Page, name: string) {
  await page.goto("/");
  await page.getByRole("link", { name }).click();
  await expect(
    page.getByRole("button", { name: /^Add / }).first(),
  ).toBeEnabled();
}

/** Puts the first dish into the cart and pays. The person is signed in, or signs in on the way. */
export async function order(page: Page, restaurant: string, user: string) {
  await openRestaurant(page, restaurant);
  await page.getByRole("button", { name: /^Add / }).first().click();
  await signIn(page, user);
  await page.getByRole("button", { name: /^Add / }).first().click();
  await page.getByRole("link", { name: "Go to checkout" }).click();
  await page.getByLabel("Address").fill("1 Example Street");
  await page.getByRole("button", { name: /^Pay / }).click();
  await expect(
    page.getByRole("heading", { name: /^Your order from / }),
  ).toBeVisible();
}
