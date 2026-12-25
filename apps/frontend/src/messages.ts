import { Problem } from "./api/client";
import type { PaymentFailure } from "./api/schema";

export const failureText: Record<NonNullable<PaymentFailure>, string> = {
  Declined:
    "Your card was declined. You have not been charged. Try another card.",
  InsufficientFunds:
    "There is not enough money on this card. You have not been charged. Try another card.",
  Timeout:
    "The payment service took too long. You have not been charged. Please try again.",
  Unavailable:
    "The payment service is not available now. You have not been charged. Please try again in a minute.",
};

const byCode: Record<string, string> = {
  payment_declined: failureText.Declined,
  payment_insufficient_funds: failureText.InsufficientFunds,
  payment_timeout: failureText.Timeout,
  payment_unavailable: failureText.Unavailable,
  wrong_status: "The order has moved on in the meantime.",
  cart_empty: "Your cart is empty.",
  cart_full: "A cart holds 20 different dishes at most.",
  restaurant_closed: "The restaurant has just closed. Your cart is kept.",
  dish_unavailable:
    "A dish in your cart is not available any more. Please remove it.",
  total_changed:
    "A price has changed. Please look at the new total and order again.",
};

/** What to tell a person. It never shows a technical text. */
export function messageFor(error: unknown): string {
  if (!(error instanceof Problem)) {
    return "Something went wrong on this page. Please load it again.";
  }
  const known = error.code ? byCode[error.code] : undefined;
  if (known) {
    return known;
  }
  switch (error.status) {
    case 0:
      return "There is no connection to Dishpatch. Please check your network and try again.";
    case 400:
      return "Please check the marked fields.";
    case 401:
      return "Please sign in again.";
    case 403:
      return "You have no access to this page.";
    case 404:
      return "We could not find this.";
    case 429:
      return "That was a little too fast. Please wait a few seconds and try again.";
    default:
      return "Dishpatch has a problem at the moment. Please try again in a minute.";
  }
}
