<script setup lang="ts">
import { computed, ref, shallowRef } from "vue";
import { useRouter } from "vue-router";
import { Problem } from "../api/client";
import type { PaymentCard } from "../api/schema";
import { createCheckout } from "../checkout";
import ErrorNote from "../components/ErrorNote.vue";
import QuantityPicker from "../components/QuantityPicker.vue";
import { formatMoney } from "../format";
import { useLoad } from "../load";
import { useCart } from "../stores/cart";

const cart = useCart();
const router = useRouter();
const {
  data: loaded,
  error,
  load,
} = useLoad(async () => {
  await cart.load();
  return true;
});
const place = createCheckout();
const address = ref("");
const note = ref("");
const card = ref<PaymentCard>("Valid");
const cards: { value: PaymentCard; title: string }[] = [
  { value: "Valid", title: "Test card that works" },
  { value: "Declined", title: "Test card that is declined" },
  { value: "InsufficientFunds", title: "Test card without money" },
];
const changing = ref<string | null>(null);
const ordering = ref(false);
const failed = shallowRef<unknown>(null);
const fields = computed(() =>
  failed.value instanceof Problem ? failed.value.fields : {},
);
const canOrder = computed(
  () =>
    cart.cart?.restaurant?.open === true &&
    cart.cart.items.every((item) => item.available) &&
    address.value.trim() !== "",
);

async function change(dishId: string, quantity: number) {
  failed.value = null;
  changing.value = dishId;
  try {
    await cart.setQuantity(dishId, quantity);
  } catch (problem) {
    failed.value = problem;
  } finally {
    changing.value = null;
  }
}

async function order() {
  if (!cart.cart || ordering.value) {
    return;
  }
  failed.value = null;
  ordering.value = true;
  try {
    const placed = await place({
      expectedTotalCents: cart.cart.totalCents,
      deliveryAddress: address.value.trim(),
      note: note.value.trim(),
      card: card.value,
    });
    cart.forget();
    await router.push(`/orders/${placed.id}`);
    cart.load().catch(() => undefined);
  } catch (problem) {
    failed.value = problem;
    if (problem instanceof Problem && problem.status === 409) {
      await load(); // the prices, the dishes or the opening have changed
    }
  } finally {
    ordering.value = false;
  }
}

void load();
</script>

<template>
  <h1 class="mt-4 mb-6">Checkout</h1>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <v-progress-linear
    v-if="!loaded && !error"
    indeterminate
    color="primary"
    aria-label="Loading your cart"
  />

  <template v-if="cart.cart">
    <div v-if="cart.cart.items.length === 0">
      <ErrorNote v-if="failed" :error="failed" />
      <p class="mb-4">Your cart is empty.</p>
      <v-btn to="/" color="primary">Find a restaurant</v-btn>
    </div>
    <form v-else class="checkout" @submit.prevent="order">
      <v-card>
        <v-card-text>
          <h2 class="mb-2">{{ cart.cart.restaurant?.name }}</h2>
          <v-alert v-if="!cart.cart.restaurant?.open" type="info" class="mb-2"
            >The restaurant is closed now. Your cart is kept.</v-alert
          >
          <ul class="lines">
            <li v-for="item in cart.cart.items" :key="item.dishId">
              <div>
                {{ item.name }}
                <p v-if="!item.available" class="text-error">
                  Not available any more
                </p>
              </div>
              <QuantityPicker
                :name="item.name"
                :quantity="item.quantity"
                :busy="changing === item.dishId || ordering"
                @change="change(item.dishId, $event)"
              />
              <span class="money">{{
                formatMoney(item.unitPriceCents * item.quantity)
              }}</span>
            </li>
          </ul>
          <p class="total">
            <span>Total</span>
            <span class="money">{{ formatMoney(cart.cart.totalCents) }}</span>
          </p>
        </v-card-text>
      </v-card>
      <v-card>
        <v-card-text>
          <h2 class="mb-4">Delivery and payment</h2>
          <v-text-field
            v-model="address"
            label="Address"
            autocomplete="street-address"
            maxlength="200"
            required
            :error-messages="fields['deliveryAddress'] ?? []"
          />
          <v-text-field
            v-model="note"
            label="Note for the kitchen (optional)"
            maxlength="500"
            :error-messages="fields['note'] ?? []"
          />
          <v-radio-group
            v-model="card"
            label="Card"
            hint="A demo: there are only test cards."
            persistent-hint
          >
            <v-radio
              v-for="choice in cards"
              :key="choice.value"
              :label="choice.title"
              :value="choice.value"
            />
          </v-radio-group>
          <ErrorNote v-if="failed" :error="failed" />
          <v-btn
            type="submit"
            color="primary"
            size="large"
            block
            class="mt-6"
            :disabled="!canOrder"
            :loading="ordering"
          >
            Pay {{ formatMoney(cart.cart.totalCents) }}
          </v-btn>
        </v-card-text>
      </v-card>
    </form>
  </template>
</template>

<style scoped>
.checkout {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 22rem), 1fr));
  gap: 1rem;
  align-items: start;
}

.lines {
  list-style: none;
  padding: 0;
}

.lines li {
  display: grid;
  grid-template-columns: 1fr auto 5rem;
  align-items: center;
  gap: 0.75rem;
  padding-block: 0.6rem;
}

.lines .money {
  text-align: end;
}

.total {
  display: flex;
  justify-content: space-between;
  font-weight: 700;
  font-size: 1.1rem;
  border-top: 1px solid rgb(var(--v-border-color), var(--v-border-opacity));
  padding-top: 0.8rem;
  margin-top: 0.4rem;
}
</style>
