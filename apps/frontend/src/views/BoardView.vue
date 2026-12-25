<script setup lang="ts">
import { computed, reactive, ref, shallowRef } from "vue";
import { api, call } from "../api/client";
import type { BoardOrder, OrderStatus } from "../api/schema";
import ErrorNote from "../components/ErrorNote.vue";
import LiveMark from "../components/LiveMark.vue";
import { formatTime, statusText } from "../format";
import { useLiveData } from "../liveData";
import { useLoad } from "../load";

type Action = "accept" | "reject" | "ready";

const board = useLoad(() => call(api.GET("/api/board")));
const orders = useLoad(() => call(api.GET("/api/board/orders")));
const refresh = useLiveData(async () => {
  if (!board.data.value) {
    await board.load();
  }
  await orders.load();
});

const columns: { title: string; statuses: OrderStatus[] }[] = [
  { title: "New", statuses: ["Paid"] },
  { title: "In the kitchen", statuses: ["Accepted", "Preparing"] },
  { title: "Waiting for the courier", statuses: ["Ready"] },
];
const shown = computed(() =>
  columns.map((column) => ({
    ...column,
    orders: (orders.data.value ?? []).filter((order) =>
      column.statuses.includes(order.status),
    ),
  })),
);

/** The status an order had when a button was pressed: the kitchen answers a moment later. */
const sent = reactive(new Map<string, OrderStatus>());
const failed = shallowRef<unknown>(null);
const rejecting = ref<string | null>(null);
const isWaiting = (order: BoardOrder) => sent.get(order.id) === order.status;

async function send(id: string, action: Action) {
  const order = orders.data.value?.find((one) => one.id === id);
  if (!order || isWaiting(order)) {
    return;
  }
  failed.value = null;
  sent.set(id, order.status);
  try {
    await call(
      api.POST(`/api/board/orders/{id}/${action}`, {
        params: { path: { id } },
      }),
    );
    // If the kitchen does not answer, the buttons come back.
    setTimeout(() => sent.delete(id), 20_000);
  } catch (problem) {
    sent.delete(id);
    failed.value = problem;
    await refresh();
  }
}

function reject() {
  const id = rejecting.value;
  rejecting.value = null;
  if (id) {
    void send(id, "reject");
  }
}
</script>

<template>
  <div
    class="d-flex flex-wrap align-center justify-space-between ga-3 mt-4 mb-6"
  >
    <h1>{{ board.data.value?.restaurant.name ?? "Order board" }}</h1>
    <LiveMark />
  </div>
  <ErrorNote
    v-if="board.error.value || orders.error.value"
    :error="board.error.value ?? orders.error.value"
    retry
    @retry="refresh"
  />
  <v-alert
    v-if="board.data.value && !board.data.value.acceptingOrders"
    type="info"
    class="mb-4"
    >The restaurant does not take new orders now.</v-alert
  >
  <ErrorNote v-if="failed" :error="failed" />
  <v-progress-linear
    v-if="!orders.data.value && !orders.error.value"
    indeterminate
    color="primary"
    aria-label="Loading the orders"
  />
  <div v-if="orders.data.value" class="board">
    <section
      v-for="column in shown"
      :key="column.title"
      :aria-label="column.title"
    >
      <h2 class="mb-3">
        {{ column.title }} <span class="muted">{{ column.orders.length }}</span>
      </h2>
      <p v-if="column.orders.length === 0" class="muted">Nothing here.</p>
      <v-card v-for="order in column.orders" :key="order.id" class="mb-3">
        <v-card-text>
          <div class="d-flex justify-space-between mb-2">
            <strong>#{{ order.id.slice(-6) }}</strong>
            <time :datetime="order.createdAt" class="muted">{{
              formatTime(order.createdAt)
            }}</time>
          </div>
          <ul class="lines">
            <li v-for="line in order.lines" :key="line.dishName">
              {{ line.quantity }} × {{ line.dishName }}
            </li>
          </ul>
          <p v-if="order.note" class="note mt-2">{{ order.note }}</p>
          <p class="muted mt-2">{{ statusText[order.status] }}</p>
          <p v-if="isWaiting(order)" class="mt-3" role="status">
            Sent to the kitchen…
          </p>
          <div
            v-else-if="order.status === 'Paid' || order.status === 'Preparing'"
            class="d-flex ga-2 mt-3"
          >
            <template v-if="order.status === 'Paid'">
              <v-btn color="primary" @click="send(order.id, 'accept')"
                >Accept</v-btn
              >
              <v-btn color="error" variant="tonal" @click="rejecting = order.id"
                >Reject</v-btn
              >
            </template>
            <v-btn v-else color="primary" @click="send(order.id, 'ready')"
              >Mark ready</v-btn
            >
          </div>
        </v-card-text>
      </v-card>
    </section>
  </div>

  <v-dialog
    :model-value="rejecting !== null"
    max-width="420"
    @update:model-value="rejecting = null"
  >
    <v-card title="Reject this order?">
      <v-card-text
        >The customer gets the money back. This cannot be undone.</v-card-text
      >
      <v-card-actions>
        <v-btn variant="text" @click="rejecting = null">Keep it</v-btn>
        <v-btn color="error" @click="reject">Reject the order</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<style scoped>
.board {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 17rem), 1fr));
  gap: 1.5rem;
  align-items: start;
}

.lines {
  list-style: none;
  padding: 0;
}

.note {
  padding: 0.4rem 0.7rem;
  border-inline-start: 3px solid rgb(var(--v-theme-accent));
  overflow-wrap: anywhere;
}
</style>
