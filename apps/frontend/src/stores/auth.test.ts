import { expect, it } from "vitest";
import { safePath } from "./auth";

it.each(["/orders", "/restaurants/1?x=2#menu"])(
  "goes back to %s after the sign-in",
  (path) => {
    expect(safePath(path)).toBe(path);
  },
);

it.each([
  "https://evil.example",
  "//evil.example",
  "/\\evil.example",
  "javascript:alert(1)",
  undefined,
  {},
])("never leaves the app: %s", (path) => {
  expect(safePath(path)).toBe("/");
});
