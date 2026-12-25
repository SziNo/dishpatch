<script setup lang="ts">
import { mdiClockOutline, mdiMagnify } from "@mdi/js";
import { computed, ref } from "vue";
import { api, call } from "../api/client";
import ErrorNote from "../components/ErrorNote.vue";
import { useLoad } from "../load";

const { data, error, loading, load } = useLoad(() =>
  call(api.GET("/api/restaurants")),
);
const search = ref("");
const shown = computed(() => {
  const text = search.value.trim().toLowerCase();
  return (data.value ?? [])
    .filter((restaurant) =>
      `${restaurant.name} ${restaurant.cuisine}`.toLowerCase().includes(text),
    )
    .sort((a, b) => Number(b.open) - Number(a.open));
});
void load();
</script>

<template>
  <h1 class="mt-4">What would you like to eat?</h1>
  <v-text-field
    v-model="search"
    label="Restaurant or cuisine"
    type="search"
    :prepend-inner-icon="mdiMagnify"
    hide-details
    class="my-6"
    max-width="480"
  />
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <v-progress-linear
    v-if="loading && !data"
    indeterminate
    color="primary"
    aria-label="Loading the restaurants"
  />
  <p v-if="data && shown.length === 0">No restaurant fits. Try another word.</p>
  <ul class="restaurants">
    <li v-for="restaurant in shown" :key="restaurant.id">
      <v-card
        :to="`/restaurants/${restaurant.id}`"
        class="h-100"
        :class="{ closed: !restaurant.open }"
      >
        <v-card-text>
          <div class="d-flex justify-space-between align-start ga-2">
            <h2>{{ restaurant.name }}</h2>
            <v-chip v-if="!restaurant.open" size="small">Closed</v-chip>
          </div>
          <p class="cuisine">{{ restaurant.cuisine }}</p>
          <p class="muted my-3">{{ restaurant.description }}</p>
          <p class="d-flex align-center ga-1">
            <v-icon :icon="mdiClockOutline" size="small" /> about
            {{ restaurant.deliveryMinutes }} minutes
          </p>
        </v-card-text>
      </v-card>
    </li>
  </ul>
</template>

<style scoped>
.restaurants {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 19rem), 1fr));
  gap: 1rem;
  list-style: none;
  padding: 0;
}

.cuisine {
  color: rgb(var(--v-theme-secondary));
  font-weight: 600;
}

.closed {
  background: transparent;
}
</style>
