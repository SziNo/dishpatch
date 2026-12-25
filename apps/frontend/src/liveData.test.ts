import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { effectScope, nextTick, type EffectScope } from "vue";
import { connected, retryDelay } from "./live";
import { useLiveData } from "./liveData";

let scope: EffectScope;

beforeEach(() => {
  vi.useFakeTimers();
  scope = effectScope();
});
afterEach(() => {
  scope.stop();
  connected.value = false;
  vi.useRealTimers();
});

const start = (active = () => true) => {
  const load = vi.fn(() => Promise.resolve());
  scope.run(() => useLiveData(load, () => true, active));
  return load;
};

it("asks every few seconds without a live connection, and rarely with one", async () => {
  const load = start();
  await vi.advanceTimersByTimeAsync(30_000);
  expect(load.mock.calls.length).toBeGreaterThanOrEqual(5);

  connected.value = true;
  await nextTick();
  load.mockClear();
  await vi.advanceTimersByTimeAsync(50_000);
  expect(load).not.toHaveBeenCalled();
  await vi.advanceTimersByTimeAsync(10_000); // the board counts as watched for about a minute
  expect(load).toHaveBeenCalledOnce();

  connected.value = false;
  await nextTick();
  load.mockClear();
  await vi.advanceTimersByTimeAsync(7_000);
  expect(load).toHaveBeenCalled();
});

it("stops when nothing can change any more, and when the page is left", async () => {
  const finished = start(() => false);
  const left = start();
  scope.stop();
  await vi.advanceTimersByTimeAsync(120_000);

  expect(finished).toHaveBeenCalledOnce();
  expect(left).toHaveBeenCalledOnce();
});

it("spreads the browsers that lost the same pod", () => {
  expect(retryDelay(0, 0)).toBe(0);
  expect(retryDelay(0, 1)).toBe(4_000);
  expect(retryDelay(2, 0.5)).toBe(8_000);
  expect(retryDelay(50, 1)).toBe(30_000);
});
