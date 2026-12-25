import { expect, test } from "@playwright/test";
import { complaints, signIn } from "./people";

test("an admin opens a restaurant with a menu, and places a person there", async ({
  page,
}) => {
  const found = complaints(page);
  const name = `Example Test Kitchen ${Date.now()}`;
  await page.goto("/admin");
  await signIn(page, "admin");

  await test.step("the overview", async () => {
    await expect(page.getByRole("row", { name: /^Delivered/ })).toBeVisible();
    await expect(page.getByRole("row", { name: /^kitchen/ })).toBeVisible();
  });

  await test.step("a new restaurant", async () => {
    await page.getByRole("link", { name: "Restaurants" }).click();
    await page.getByRole("link", { name: "New restaurant" }).click();
    await page.getByLabel("Name").fill(name);
    await page.getByLabel("Cuisine").fill("Test");
    await page.getByLabel("Sunday", { exact: true }).uncheck();
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByRole("heading", { name })).toBeVisible();
    await expect(page.getByLabel("Sunday", { exact: true })).not.toBeChecked();
  });

  await test.step("a menu", async () => {
    await page.getByRole("button", { name: "Add a category" }).click();
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel("Name").fill("Soups");
    await dialog.getByRole("button", { name: "Save" }).click();
    await page.getByRole("button", { name: "Add a dish" }).click();
    await dialog.getByLabel("Name").fill("Test Soup");
    await dialog.getByLabel("Price").fill("seven");
    await dialog.getByRole("button", { name: "Save" }).click();
    await expect(dialog.getByText("A price looks like 7.80.")).toBeVisible();
    await dialog.getByLabel("Price").fill("7.80");
    await dialog.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("€7.80")).toBeVisible();
  });

  await test.step("a person's restaurant", async () => {
    await page.getByRole("link", { name: "Staff" }).click();
    const choice = page.getByRole("combobox", {
      name: "Restaurant of Demo Admin",
    });
    await choice.press("Enter");
    await page.getByRole("option", { name: "Example Bistro" }).click();
    await expect(choice).toHaveValue("Example Bistro"); // the page shows what is stored
    await page.reload();
    await expect(choice).toHaveValue("Example Bistro");
  });

  expect(found).toEqual([]);
});

test("a customer has no admin page", async ({ page }) => {
  await page.goto("/admin");
  await signIn(page, "customer-5");
  await expect(
    page.getByRole("heading", { name: "This page is not for your account." }),
  ).toBeVisible();
});
