<script setup lang="ts">
import { computed } from "vue";
import { api, call } from "../api/client";
import type { OrderStatus } from "../api/schema";
import ErrorNote from "../components/ErrorNote.vue";
import LiveMark from "../components/LiveMark.vue";
import StatusChip from "../components/StatusChip.vue";
import {
  formatMoment,
  formatMoney,
  formatTime,
  isFinished,
  statusText,
} from "../format";
import { useLiveData } from "../liveData";
import { useLoad } from "../load";
import { failureText } from "../messages";

const props = defineProps<{ id: string }>();
const { data, error, load } = useLoad(() =>
  call(api.GET("/api/orders/{id}", { params: { path: { id: props.id } } })),
);

useLiveData(
  load,
  (change) => change.orderId === props.id,
  () => !data.value || !isFinished(data.value.status),
);

/** The usual way of an order; what is still to come is shown pale. */
const way: OrderStatus[] = [
  "Accepted",
  "Preparing",
  "Ready",
  "PickedUp",
  "OnTheWay",
  "Delivered",
];
const toCome = computed(() => {
  const order = data.value;
  return !order || order.status === "Placed" || isFinished(order.status)
    ? []
    : way.slice(way.indexOf(order.status) + 1);
});
</script>

<template>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <v-progress-linear
    v-if="!data && !error"
    indeterminate
    color="primary"
    aria-label="Loading the order"
  />
  <template v-if="data">
    <h1 class="mt-4">Your order from {{ data.restaurant.name }}</h1>
    <p class="muted mb-4">{{ formatMoment(data.createdAt) }}</p>
    <div class="d-flex align-center ga-4">
      <StatusChip :status="data.status" />
      <LiveMark v-if="!isFinished(data.status)" />
    </div>
    <v-alert v-if="data.paymentFailure" type="error" class="mt-4">{{
      failureText[data.paymentFailure]
    }}</v-alert>
    <v-alert v-if="data.status === 'Rejected'" type="info" class="mt-4"
      >The restaurant could not take this order. You get your money
      back.</v-alert
    >
    <div class="order mt-6">
      <v-card>
        <v-card-text>
          <h2 class="mb-3">What happened</h2>
          <ol class="timeline" aria-live="polite">
            <li v-for="step in data.timeline" :key="step.status">
              <strong>{{ statusText[step.status] }}</strong>
              <time :datetime="step.occurredAt" class="muted">{{
                formatTime(step.occurredAt)
              }}</time>
            </li>
            <li v-for="status in toCome" :key="status" class="to-come">
              {{ statusText[status] }}
            </li>
          </ol>
        </v-card-text>
      </v-card>
      <v-card>
        <v-card-text>
          <h2 class="mb-3">What you ordered</h2>
          <ul class="lines">
            <li v-for="line in data.lines" :key="line.dishId">
              <span>{{ line.quantity }} × {{ line.name }}</span>
              <span class="money">{{
                formatMoney(line.unitPriceCents * line.quantity)
              }}</span>
            </li>
            <li class="total">
              <span>Total</span>
              <span class="money">{{ formatMoney(data.totalCents) }}</span>
            </li>
          </ul>
          <p class="mt-4">To: {{ data.deliveryAddress }}</p>
          <p v-if="data.note" class="muted">Note: {{ data.note }}</p>
        </v-card-text>
      </v-card>
    </div>
  </template>
</template>

<style scoped>
.order {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr));
  gap: 1rem;
  align-items: start;
}

.timeline,
.lines {
  list-style: none;
  padding: 0;
}

.timeline li {
  display: flex;
  justify-content: space-between;
  padding: 0 0 1rem 1.4rem;
  position: relative;
}

.timeline li::before {
  content: "";
  position: absolute;
  left: 0;
  top: 0.4rem;
  width: 0.65rem;
  height: 0.65rem;
  border-radius: 50%;
  background: rgb(var(--v-theme-primary));
}

.timeline li:not(:last-child)::after {
  content: "";
  position: absolute;
  left: 0.27rem;
  top: 1.1rem;
  bottom: -0.3rem;
  width: 2px;
  background: rgb(var(--v-theme-primary), 0.3);
}

.to-come {
  opacity: 0.55;
}

.to-come::before {
  background: transparent !important;
  border: 2px solid rgb(var(--v-theme-primary));
}

.lines li {
  display: flex;
  justify-content: space-between;
  gap: 1rem;
  padding-block: 0.3rem;
}

.total {
  font-weight: 700;
}
</style>
