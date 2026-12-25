import type { DayHours, OrderStatus } from "./api/schema";

const money = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});
const moment = new Intl.DateTimeFormat("en-GB", {
  dateStyle: "medium",
  timeStyle: "short",
});
const time = new Intl.DateTimeFormat("en-GB", { timeStyle: "medium" });

export const formatMoney = (cents: number) => money.format(cents / 100);
export const formatMoment = (iso: string) => moment.format(new Date(iso));
export const formatTime = (iso: string) => time.format(new Date(iso));

/** "10:00 – 22:00"; the same time twice means day and night. */
export const formatHours = (day: DayHours) =>
  day.opens === day.closes
    ? "open 24 hours"
    : `${day.opens.slice(0, 5)} – ${day.closes.slice(0, 5)}`;

export const statusText: Record<OrderStatus, string> = {
  Placed: "Placed",
  PaymentFailed: "Payment failed",
  Paid: "Paid",
  Rejected: "Rejected by the restaurant",
  Accepted: "Accepted",
  Preparing: "In the kitchen",
  Ready: "Ready for pick-up",
  PickedUp: "With the courier",
  OnTheWay: "On the way",
  Delivered: "Delivered",
};

/** No more steps will come. */
export const isFinished = (status: OrderStatus) =>
  ["PaymentFailed", "Rejected", "Delivered"].includes(status);

/** "7.80" or "7,8" in cents; null when it is no price. */
export const parseMoney = (text: string) => {
  const match = /^(\d{1,4})(?:[.,](\d{1,2}))?$/.exec(text.trim());
  return match
    ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0"))
    : null;
};
