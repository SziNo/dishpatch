import { expect, test } from "@playwright/test";
import { complaints, order, signIn } from "./people";

// Open day and night, so the tests work at any hour.
const deli = "Example Corner Deli";

test("the restaurant takes an order, and the customer sees it live", async ({
  browser,
}) => {
  const staff = await (await browser.newContext()).newPage();
  const customer = await (await browser.newContext()).newPage();
  const found = [complaints(staff), complaints(customer)];

  await staff.goto("/board");
  await signIn(staff, "staff-corner-deli");
  await expect(staff.getByRole("heading", { name: deli })).toBeVisible();
  await expect(staff.getByText("Live", { exact: true })).toBeVisible();

  await order(customer, deli, "customer-1");
  await expect(customer.getByText("Live", { exact: true })).toBeVisible();
  // From here on only the live connection can bring a change in time: the reading in the background
  // comes after 55 seconds. A command that overtakes its order is tried again after 5.
  const soon = { timeout: 15_000 };

  const fresh = staff.getByRole("region", { name: "New" });
  const kitchen = staff.getByRole("region", { name: "In the kitchen" });
  const timeline = customer.locator(".timeline li:not(.to-come)");
  await fresh.getByRole("button", { name: "Accept" }).click(soon);
  await expect(kitchen.getByRole("button", { name: "Mark ready" })).toBeVisible(
    soon,
  );
  await expect(timeline.getByText("Accepted")).toBeVisible(soon);

  await kitchen.getByRole("button", { name: "Mark ready" }).click();
  await expect(timeline.getByText("Ready for pick-up")).toBeVisible(soon);
  await expect(timeline.getByText("Delivered")).toBeVisible({
    timeout: 30_000,
  });
  await expect(customer.getByText("Live", { exact: true })).toBeHidden();

  expect(found).toEqual([[], []]);
});

test("without WebSockets the order is still followed", async ({ page }) => {
  await page.routeWebSocket(/hubs/, (socket) => {
    void socket.close();
  });
  await order(page, "Example Night Grill", "customer-4");

  await expect(page.getByText("Updates every few seconds")).toBeVisible();
  await expect(
    page.locator(".timeline li:not(.to-come)").getByText("Delivered"),
  ).toBeVisible({ timeout: 40_000 });
});

test("a lost connection comes back by itself", async ({ page }) => {
  let broken = false;
  let lose: () => void = () => undefined;
  await page.routeWebSocket(/hubs/, (socket) => {
    if (broken) {
      void socket.close();
      return;
    }
    socket.connectToServer();
    lose = () => void socket.close();
  });
  const live = page.getByText("Live", { exact: true });
  await page.goto("/board");
  await signIn(page, "staff-night-grill");
  await expect(live).toBeVisible();

  // First the open connection goes away, then a try to come back fails.
  broken = true;
  lose();
  await expect(page.getByText("Updates every few seconds")).toBeVisible();
  await page.waitForTimeout(5_000);
  broken = false;
  await expect(live).toBeVisible({ timeout: 30_000 });
});

test("somebody who is too fast gets a kind answer", async ({ page }) => {
  await page.route("**/api/restaurants", (route) =>
    route.fulfill({ status: 429, body: "Too Many Requests" }),
  );
  await page.goto("/");
  await expect(page.getByText("a little too fast")).toBeVisible();

  await page.unroute("**/api/restaurants");
  await page.getByRole("button", { name: "Try again" }).click();
  await expect(page.getByText(deli)).toBeVisible();
});
