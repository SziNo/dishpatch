import { expect, it } from "vitest";
import { parseMoney } from "./format";

it.each([
  ["7.80", 780],
  ["7,8", 780],
  [" 12 ", 1200],
  ["0.05", 5],
])("reads %s as a price", (text, cents) => {
  expect(parseMoney(text)).toBe(cents);
});

it.each(["", "7.805", "-1", "1e3", "7.80 €", "1.234,50"])(
  "does not guess what %s means",
  (text) => {
    expect(parseMoney(text)).toBeNull();
  },
);
