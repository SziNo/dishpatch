<script setup lang="ts">
import { onBeforeUnmount } from "vue";
import { api, call } from "../api/client";
import ErrorNote from "../components/ErrorNote.vue";
import StatusChip from "../components/StatusChip.vue";
import {
  formatMoment,
  formatMoney,
  formatTime,
  isFinished,
  statusText,
} from "../format";
import { useLoad } from "../load";

const props = defineProps<{ id: string }>();
const { data, error, load } = useLoad(() =>
  call(api.GET("/api/orders/{id}", { params: { path: { id: props.id } } })),
);

const timer = setInterval(() => {
  if (data.value && isFinished(data.value.status)) {
    clearInterval(timer);
  } else {
    void load();
  }
}, 5_000);
onBeforeUnmount(() => {
  clearInterval(timer);
});
void load();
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
    <StatusChip :status="data.status" />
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
