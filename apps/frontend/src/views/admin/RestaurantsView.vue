<script setup lang="ts">
import { api, call } from "../../api/client";
import ErrorNote from "../../components/ErrorNote.vue";
import { useLoad } from "../../load";

const { data, error, load } = useLoad(() => call(api.GET("/api/restaurants")));
void load();
</script>

<template>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <v-btn to="/admin/restaurants/new" color="primary" class="mb-4"
    >New restaurant</v-btn
  >
  <v-card v-if="data">
    <v-list>
      <v-list-item
        v-for="restaurant in data"
        :key="restaurant.id"
        :to="`/admin/restaurants/${restaurant.id}`"
        :title="restaurant.name"
        :subtitle="`${restaurant.cuisine} · ${restaurant.open ? 'open' : 'closed'}`"
      />
    </v-list>
  </v-card>
</template>
