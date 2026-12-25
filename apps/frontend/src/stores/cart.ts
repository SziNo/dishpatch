import { defineStore } from "pinia";
import { computed, ref } from "vue";
import { api, call } from "../api/client";
import type { Cart } from "../api/schema";

/** The cart is kept by the API; this is its last answer. */
export const useCart = defineStore("cart", () => {
  const cart = ref<Cart | null>(null);
  const count = computed(
    () => cart.value?.items.reduce((sum, item) => sum + item.quantity, 0) ?? 0,
  );

  const quantityOf = (dishId: string) =>
    cart.value?.items.find((item) => item.dishId === dishId)?.quantity ?? 0;

  async function load() {
    cart.value = await call(api.GET("/api/cart"));
  }

  async function setQuantity(dishId: string, quantity: number) {
    const params = { path: { dishId } };
    cart.value = await call(
      quantity > 0
        ? api.PUT("/api/cart/items/{dishId}", { params, body: { quantity } })
        : api.DELETE("/api/cart/items/{dishId}", { params }),
    );
  }

  async function empty() {
    cart.value = await call(api.DELETE("/api/cart"));
  }

  function forget() {
    cart.value = null;
  }

  return { cart, count, quantityOf, load, setQuantity, empty, forget };
});
