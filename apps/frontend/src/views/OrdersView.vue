<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { api, call } from "../api/client";
import ErrorNote from "../components/ErrorNote.vue";
import StatusChip from "../components/StatusChip.vue";
import { formatMoment, formatMoney } from "../format";
import { useLiveData } from "../liveData";
import { useLoad } from "../load";

const page = ref(1);
const { data, error, load } = useLoad(() =>
  call(
    api.GET("/api/orders", {
      params: { query: { page: page.value, pageSize: 10 } },
    }),
  ),
);
const pages = computed(() =>
  data.value ? Math.ceil(data.value.total / data.value.pageSize) : 0,
);
const refresh = useLiveData(load);
watch(page, refresh);
</script>

<template>
  <h1 class="mt-4 mb-6">My orders</h1>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <v-progress-linear
    v-if="!data && !error"
    indeterminate
    color="primary"
    aria-label="Loading your orders"
  />
  <template v-if="data">
    <div v-if="data.total === 0">
      <p class="mb-4">You have not ordered yet.</p>
      <v-btn to="/" color="primary">Find a restaurant</v-btn>
    </div>
    <v-card
      v-for="order in data.items"
      :key="order.id"
      :to="`/orders/${order.id}`"
      class="mb-3"
    >
      <v-card-text class="d-flex flex-wrap align-center ga-3">
        <div class="flex-grow-1">
          <h2>{{ order.restaurantName }}</h2>
          <span class="muted">{{ formatMoment(order.createdAt) }}</span>
        </div>
        <StatusChip :status="order.status" />
        <span class="money">{{ formatMoney(order.totalCents) }}</span>
      </v-card-text>
    </v-card>
    <v-pagination v-if="pages > 1" v-model="page" :length="pages" />
  </template>
</template>
