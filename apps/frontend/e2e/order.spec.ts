import { expect, test } from "@playwright/test";
import { complaints, openRestaurant, signIn } from "./people";

test("a customer signs in, orders, and pays with a second card", async ({
  page,
}) => {
  const found = complaints(page);
  await openRestaurant(page, "Example Corner Deli");
  const menu = page.url();

  await test.step("the sign-in comes back to the same menu", async () => {
    await page.getByRole("button", { name: /^Add / }).first().click();
    await signIn(page, "customer-2");
    await expect(page).toHaveURL(menu);
  });

  await test.step("a reload keeps the person signed in", async () => {
    await page.reload();
    await expect(page.getByRole("link", { name: "My orders" })).toBeVisible();
  });

  await test.step("a dish goes into the cart", async () => {
    await page.getByRole("button", { name: /^Add / }).first().click();
    await page.getByRole("button", { name: /^One .* more$/ }).click();
    await expect(
      page.getByRole("link", { name: "Cart, 2 dishes" }),
    ).toBeVisible();
    await page.getByRole("link", { name: "Go to checkout" }).click();
  });

  await test.step("a declined card is said clearly, and the cart stays", async () => {
    await page.getByLabel("Address").fill("1 Example Street");
    await page
      .getByRole("radio", { name: "Test card that is declined" })
      .check();
    await page.getByRole("button", { name: /^Pay / }).click();
    await expect(page.getByText("Your card was declined")).toBeVisible();
  });

  await test.step("another card works, and the order is followed", async () => {
    await page.getByRole("radio", { name: "Test card that works" }).check();
    await page.getByRole("button", { name: /^Pay / }).click();
    await expect(
      page.getByRole("heading", { name: /^Your order from / }),
    ).toBeVisible();
    await expect(page.locator(".timeline")).toContainText("Paid");
  });

  await test.step("signing out", async () => {
    await page.getByRole("button", { name: "Account" }).click();
    await page.getByText("Sign out").click();
    await expect(page.getByRole("button", { name: "Sign in" })).toBeVisible();
  });

  expect(found).toEqual([]);
});

test("a page that needs a sign-in asks for it, and opens afterwards", async ({
  page,
}) => {
  await page.goto("/orders?from=mail");
  await signIn(page, "customer-3");
  await expect(page).toHaveURL("/orders?from=mail");
  await expect(page.getByRole("heading", { name: "My orders" })).toBeVisible();
});

test("without the identity provider there is a message, not an empty page", async ({
  page,
}) => {
  await page.route(/8180/, (route) => route.abort());
  await page.goto("/orders?from=mail");
  await expect(page.getByText("sign-in is not available")).toBeVisible();

  await page.unroute(/8180/);
  await page.getByRole("button", { name: "Try again" }).click();
  await signIn(page, "customer-3");
  await expect(page).toHaveURL("/orders?from=mail");
});
