import { expect, it, vi } from "vitest";
import { createCheckout } from "./checkout";

const input = {
  expectedTotalCents: 100,
  deliveryAddress: "1 Example Street",
  note: "",
  card: "Valid",
} as const;

/** The checkout ids of tries that get these answers. */
async function idsAfter(...answers: (Response | Error)[]) {
  const ids: string[] = [];
  vi.spyOn(globalThis, "fetch").mockImplementation(async (request) => {
    ids.push(
      ((await (request as Request).json()) as { checkoutId: string })
        .checkoutId,
    );
    const next = answers[ids.length - 1];
    if (next instanceof Response) {
      return next;
    }
    throw next ?? new Error("no answer left");
  });
  const place = createCheckout();
  for (let i = 0; i < answers.length; i++) {
    await place(input).catch(() => undefined);
  }
  return ids;
}
const problem = (status: number, code?: string) =>
  new Response(JSON.stringify({ code }), { status });

it("sends the same id again while nobody knows whether the first try arrived", async () => {
  const [first, second, third] = await idsAfter(
    new TypeError("no network"),
    problem(504),
    problem(201),
  );

  expect(second).toBe(first);
  expect(third).toBe(first);
});

it("starts a new order after a payment that failed", async () => {
  const [first, second] = await idsAfter(
    problem(402, "payment_declined"),
    problem(201),
  );

  expect(second).not.toBe(first);
});
