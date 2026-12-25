import { afterEach, describe, expect, it, vi } from "vitest";
import { messageFor } from "../messages";
import { api, call, Problem, useToken } from "./client";

const answer = (status: number, body?: unknown) =>
  vi.spyOn(globalThis, "fetch").mockResolvedValue(
    new Response(JSON.stringify(body ?? {}), {
      status,
      headers: { "Content-Type": "application/problem+json" },
    }),
  );
const failure = async () => {
  try {
    await call(api.GET("/api/cart"));
  } catch (error) {
    return error as Problem;
  }
  throw new Error("it did not fail");
};

afterEach(() => {
  useToken(
    () => undefined,
    () => undefined,
  );
});

describe("a call of the API", () => {
  it("carries the token", async () => {
    const fetched = answer(200, { items: [] });
    useToken(
      () => "abc",
      () => undefined,
    );

    await call(api.GET("/api/cart"));

    expect(
      (fetched.mock.calls[0]?.[0] as Request).headers.get("Authorization"),
    ).toBe("Bearer abc");
  });

  it("gives the code and the wrong fields of a problem", async () => {
    answer(400, {
      code: "total_changed",
      errors: { note: ["too long"] },
      orderId: "o1",
    });

    expect(await failure()).toMatchObject({
      status: 400,
      code: "total_changed",
      fields: { note: ["too long"] },
      orderId: "o1",
    });
  });

  it("tells the sign-in about a refused token, and only then", async () => {
    const refused = vi.fn();
    useToken(() => "old", refused);

    answer(403);
    await failure();
    expect(refused).not.toHaveBeenCalled();

    answer(401);
    await failure();
    expect(refused).toHaveBeenCalledOnce();
  });

  it("is a problem too when nothing answers, or not in JSON", async () => {
    vi.spyOn(globalThis, "fetch").mockRejectedValue(
      new TypeError("no network"),
    );
    expect(messageFor(await failure())).toContain("no connection");

    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      new Response("<html>", { status: 502 }),
    );
    expect(messageFor(await failure())).toContain("has a problem");
  });
});

describe("the message", () => {
  it("is kind when somebody is too fast", () => {
    expect(messageFor(new Problem(429))).toContain("wait a few seconds");
  });

  it("never shows an unknown code", () => {
    expect(messageFor(new Problem(500, "sql_state_42"))).not.toContain("sql");
  });
});
