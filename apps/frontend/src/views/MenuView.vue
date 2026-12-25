<script setup lang="ts">
import { computed, ref, shallowRef } from "vue";
import { useRoute } from "vue-router";
import { api, call, Problem } from "../api/client";
import type { MenuDish } from "../api/schema";
import ErrorNote from "../components/ErrorNote.vue";
import QuantityPicker from "../components/QuantityPicker.vue";
import { formatHours, formatMoney } from "../format";
import { useLoad } from "../load";
import { useAuth } from "../stores/auth";
import { useCart } from "../stores/cart";

const props = defineProps<{ id: string }>();
const auth = useAuth();
const cart = useCart();
const route = useRoute();
const params = { path: { id: props.id } };
const { data, error, load } = useLoad(async () => {
  const [restaurant, menu] = await Promise.all([
    call(api.GET("/api/restaurants/{id}", { params })),
    call(api.GET("/api/restaurants/{id}/menu", { params })),
  ]);
  return { restaurant, menu };
});
const busy = ref<string | null>(null);
const failed = shallowRef<unknown>(null);
/** A dish that waits for "empty the other cart?". */
const waiting = shallowRef<MenuDish | null>(null);
const inCartHere = computed(
  () => cart.count > 0 && cart.cart?.restaurant?.id === props.id,
);

async function change(dish: MenuDish, quantity: number) {
  failed.value = null;
  busy.value = dish.id;
  try {
    if (!auth.signedIn) {
      await auth.signIn(route.fullPath);
      return;
    }
    await cart.setQuantity(dish.id, quantity);
  } catch (problem) {
    if (problem instanceof Problem && problem.code === "other_restaurant") {
      waiting.value = dish;
    } else {
      failed.value = problem;
    }
  } finally {
    busy.value = null;
  }
}

async function startAgain() {
  const dish = waiting.value;
  waiting.value = null;
  if (dish) {
    try {
      await cart.empty();
    } catch (problem) {
      failed.value = problem;
      return;
    }
    await change(dish, 1);
  }
}

void load();
</script>

<template>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <v-progress-linear
    v-if="!data && !error"
    indeterminate
    color="primary"
    aria-label="Loading the menu"
  />
  <template v-if="data">
    <h1 class="mt-4">{{ data.restaurant.name }}</h1>
    <p class="muted mb-2">
      {{ data.restaurant.cuisine }} · about
      {{ data.restaurant.deliveryMinutes }} minutes
    </p>
    <p>{{ data.restaurant.description }}</p>
    <details class="my-3">
      <summary>Opening hours</summary>
      <table>
        <tbody>
          <tr v-for="day in data.restaurant.openingHours" :key="day.day">
            <th scope="row">{{ day.day }}</th>
            <td>{{ formatHours(day) }}</td>
          </tr>
        </tbody>
      </table>
    </details>
    <v-alert v-if="!data.restaurant.open" type="info"
      >Closed now. You can look at the menu, but not order.</v-alert
    >
    <ErrorNote v-if="failed" :error="failed" />

    <section
      v-for="category in data.menu.categories"
      :key="category.id"
      class="mt-8"
    >
      <h2 class="mb-3">{{ category.name }}</h2>
      <v-card>
        <ul class="dishes">
          <li
            v-for="dish in category.dishes"
            :key="dish.id"
            :class="{ gone: !dish.available }"
          >
            <div>
              <h3>{{ dish.name }}</h3>
              <p class="muted">{{ dish.description }}</p>
            </div>
            <span class="money">{{ formatMoney(dish.priceCents) }}</span>
            <div class="action">
              <span v-if="!dish.available">Sold out</span>
              <QuantityPicker
                v-else-if="cart.quantityOf(dish.id) > 0"
                :name="dish.name"
                :quantity="cart.quantityOf(dish.id)"
                :busy="busy === dish.id"
                @change="change(dish, $event)"
              />
              <v-btn
                v-else
                color="primary"
                variant="tonal"
                :disabled="!data.restaurant.open"
                :loading="busy === dish.id"
                :aria-label="`Add ${dish.name}`"
                @click="change(dish, 1)"
              >
                Add
              </v-btn>
            </div>
          </li>
        </ul>
      </v-card>
    </section>

    <div v-if="inCartHere && cart.cart" class="to-checkout">
      <v-btn to="/checkout" color="primary" size="large">
        Go to checkout ·
        <span class="money">{{ formatMoney(cart.cart.totalCents) }}</span>
      </v-btn>
    </div>
  </template>

  <v-dialog
    :model-value="waiting !== null"
    max-width="440"
    @update:model-value="waiting = null"
  >
    <v-card title="Start a new cart?">
      <v-card-text>
        Your cart has dishes from
        {{ cart.cart?.restaurant?.name ?? "another restaurant" }}. An order
        comes from one restaurant, so they would be removed.
      </v-card-text>
      <v-card-actions>
        <v-btn variant="text" @click="waiting = null">Keep my cart</v-btn>
        <v-btn color="primary" @click="startAgain">Start a new cart</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<style scoped>
.dishes {
  list-style: none;
  padding: 0;
}

.dishes li {
  display: grid;
  grid-template-columns: 1fr auto 8rem;
  align-items: center;
  gap: 1rem;
  padding: 0.9rem 1rem;
}

.dishes li + li {
  border-top: 1px solid rgb(var(--v-border-color), var(--v-border-opacity));
}

.dishes h3 {
  font-size: 1.05rem;
}

.action {
  text-align: end;
}

.gone {
  opacity: 0.65;
}

th {
  text-align: start;
  font-weight: normal;
  padding-inline-end: 1.5rem;
}

.to-checkout {
  position: sticky;
  bottom: 1rem;
  margin-top: 1.5rem;
  text-align: center;
}

@media (max-width: 599px) {
  .dishes li {
    grid-template-columns: 1fr auto;
  }

  .action {
    grid-column: 1 / -1;
  }
}
</style>
