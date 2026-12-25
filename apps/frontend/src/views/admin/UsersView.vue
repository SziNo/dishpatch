<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import { api, call } from "../../api/client";
import ErrorNote from "../../components/ErrorNote.vue";
import { useLoad } from "../../load";

const page = ref(1);
const users = useLoad(() =>
  call(
    api.GET("/api/admin/users", {
      params: { query: { page: page.value, pageSize: 20 } },
    }),
  ),
);
const restaurants = useLoad(() => call(api.GET("/api/restaurants")));
const choices = computed(() => [
  { title: "No restaurant", value: null },
  ...(restaurants.data.value ?? []).map((one) => ({
    title: one.name,
    value: one.id,
  })),
]);
const pages = computed(() =>
  users.data.value
    ? Math.ceil(users.data.value.total / users.data.value.pageSize)
    : 0,
);
const failed = shallowRef<unknown>(null);
const saving = ref<string | null>(null);

async function assign(id: string, restaurantId: string | null) {
  failed.value = null;
  saving.value = id;
  try {
    await call(
      api.PUT("/api/admin/users/{id}/restaurant", {
        params: { path: { id } },
        body: { restaurantId },
      }),
    );
  } catch (problem) {
    failed.value = problem;
  } finally {
    await users.load(); // what is stored now, whatever happened
    saving.value = null;
  }
}

void restaurants.load();
watch(page, users.load, { immediate: true });
</script>

<template>
  <p class="mb-4">
    Here you say where somebody works. Who is staff or admin is set at the
    identity provider. People are listed after their first sign-in.
  </p>
  <ErrorNote
    v-if="users.error.value || restaurants.error.value"
    :error="users.error.value ?? restaurants.error.value"
  />
  <ErrorNote v-if="failed" :error="failed" />
  <v-card v-if="users.data.value && restaurants.data.value">
    <ul class="users">
      <li v-for="user in users.data.value.items" :key="user.id">
        <span>{{ user.displayName }}</span>
        <v-select
          :model-value="user.restaurantId"
          :items="choices"
          :label="`Restaurant of ${user.displayName}`"
          :loading="saving === user.id"
          :disabled="saving === user.id"
          density="compact"
          hide-details
          @update:model-value="assign(user.id, $event)"
        />
      </li>
    </ul>
  </v-card>
  <v-pagination v-if="pages > 1" v-model="page" :length="pages" class="mt-4" />
</template>

<style scoped>
.users {
  list-style: none;
  padding: 0.5rem 1rem;
}

.users li {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 14rem), 1fr));
  align-items: center;
  gap: 0.5rem 1rem;
  padding-block: 0.6rem;
}
</style>
