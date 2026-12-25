<script setup lang="ts">
import { computed, ref, shallowRef } from "vue";
import { useRouter } from "vue-router";
import { api, call, Problem } from "../../api/client";
import type { DayOfWeek, RestaurantInput } from "../../api/schema";
import ErrorNote from "../../components/ErrorNote.vue";
import { useLoad } from "../../load";
import MenuEditor from "./MenuEditor.vue";

const props = defineProps<{ id?: string }>();
const router = useRouter();

const week: DayOfWeek[] = [
  "Monday",
  "Tuesday",
  "Wednesday",
  "Thursday",
  "Friday",
  "Saturday",
  "Sunday",
];
const form = ref({
  name: "",
  cuisine: "",
  description: "",
  acceptingOrders: true,
  deliveryMinutes: 30,
  preparationSeconds: 60,
});
const days = ref(
  week.map((day) => ({ day, open: true, opens: "10:00", closes: "22:00" })),
);

const { data, error, load } = useLoad(async () => {
  if (!props.id) {
    return true;
  }
  const found = await call(
    api.GET("/api/admin/restaurants/{id}", {
      params: { path: { id: props.id } },
    }),
  );
  form.value = {
    name: found.name,
    cuisine: found.cuisine,
    description: found.description,
    acceptingOrders: found.acceptingOrders,
    deliveryMinutes: found.deliveryMinutes,
    preparationSeconds: found.preparationSeconds,
  };
  days.value = week.map((day) => {
    const hours = found.openingHours.find((one) => one.day === day);
    return {
      day,
      open: hours !== undefined,
      opens: hours?.opens.slice(0, 5) ?? "10:00",
      closes: hours?.closes.slice(0, 5) ?? "22:00",
    };
  });
  return true;
});

const saving = ref(false);
const saved = ref(false);
const failed = shallowRef<unknown>(null);
const fields = computed(() =>
  failed.value instanceof Problem ? failed.value.fields : {},
);

async function save() {
  failed.value = null;
  saved.value = false;
  saving.value = true;
  const body: RestaurantInput = {
    ...form.value,
    name: form.value.name.trim(),
    cuisine: form.value.cuisine.trim(),
    description: form.value.description.trim(),
    openingHours: days.value
      .filter((day) => day.open)
      .map(({ day, opens, closes }) => ({
        day,
        opens: `${opens}:00`,
        closes: `${closes}:00`,
      })),
  };
  try {
    if (props.id) {
      await call(
        api.PUT("/api/admin/restaurants/{id}", {
          params: { path: { id: props.id } },
          body,
        }),
      );
      saved.value = true;
    } else {
      const { id } = await call(api.POST("/api/admin/restaurants", { body }));
      await router.replace(`/admin/restaurants/${id}`);
    }
  } catch (problem) {
    failed.value = problem;
  } finally {
    saving.value = false;
  }
}

void load();
</script>

<template>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <template v-if="data">
    <h2 class="mb-4">{{ id ? form.name : "New restaurant" }}</h2>
    <v-card class="mb-8">
      <v-card-text>
        <form @submit.prevent="save">
          <v-text-field
            v-model="form.name"
            label="Name"
            maxlength="100"
            required
            :error-messages="fields['name'] ?? []"
          />
          <v-text-field
            v-model="form.cuisine"
            label="Cuisine"
            maxlength="50"
            required
            :error-messages="fields['cuisine'] ?? []"
          />
          <v-text-field
            v-model="form.description"
            label="Description"
            maxlength="500"
            :error-messages="fields['description'] ?? []"
          />
          <v-text-field
            v-model.number="form.deliveryMinutes"
            label="Delivery time (minutes)"
            type="number"
            min="1"
            max="240"
            required
            :error-messages="fields['deliveryMinutes'] ?? []"
          />
          <v-text-field
            v-model.number="form.preparationSeconds"
            label="Preparation (seconds)"
            type="number"
            min="1"
            max="3600"
            required
            :error-messages="fields['preparationSeconds'] ?? []"
          />
          <v-switch
            v-model="form.acceptingOrders"
            label="Takes orders"
            color="primary"
          />
          <fieldset class="mb-4">
            <legend class="mb-2">Opening hours</legend>
            <div v-for="day in days" :key="day.day" class="day">
              <v-checkbox
                v-model="day.open"
                :label="day.day"
                hide-details
                color="primary"
              />
              <template v-if="day.open">
                <input
                  v-model="day.opens"
                  type="time"
                  required
                  :aria-label="`${day.day}, opens`"
                />
                <input
                  v-model="day.closes"
                  type="time"
                  required
                  :aria-label="`${day.day}, closes`"
                />
              </template>
              <span v-else class="muted">closed</span>
            </div>
          </fieldset>
          <ErrorNote v-if="failed" :error="failed" />
          <v-alert v-if="saved" type="success" role="status" class="mb-4"
            >Saved.</v-alert
          >
          <v-btn type="submit" color="primary" :loading="saving">Save</v-btn>
        </form>
      </v-card-text>
    </v-card>
    <MenuEditor v-if="id" :restaurant-id="id" />
  </template>
</template>

<style scoped>
fieldset {
  border: 0;
  padding: 0;
}

.day {
  display: grid;
  grid-template-columns: 10rem repeat(2, minmax(0, 7rem));
  align-items: center;
  gap: 0.75rem;
}

.day input[type="time"] {
  border: 1px solid rgb(var(--v-theme-on-surface), 0.4);
  border-radius: 4px;
  padding: 0.3rem 0.5rem;
  min-width: 0;
}
</style>
