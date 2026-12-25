import { api, call, Problem } from "./api/client";
import type { CheckoutInput, OrderDetails } from "./api/schema";

/**
 * One checkout. The id is what protects from paying twice: while nobody knows whether the last try
 * arrived (no answer, a broken gateway), the next try sends the same id, and the API finds the same
 * order. After a payment that surely failed, the next try is a new order and gets a new id.
 */
export function createCheckout() {
  let checkoutId = crypto.randomUUID();

  return async (
    input: Omit<CheckoutInput, "checkoutId">,
  ): Promise<OrderDetails> => {
    try {
      return await call(
        api.POST("/api/orders", { body: { ...input, checkoutId } }),
      );
    } catch (error) {
      if (error instanceof Problem && error.code?.startsWith("payment_")) {
        checkoutId = crypto.randomUUID();
      }
      throw error;
    }
  };
}
