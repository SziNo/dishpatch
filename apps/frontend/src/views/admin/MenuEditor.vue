<script setup lang="ts">
import { computed, ref, shallowRef } from "vue";
import { api, call, Problem } from "../../api/client";
import type { MenuDish, MenuSection } from "../../api/schema";
import ErrorNote from "../../components/ErrorNote.vue";
import { formatMoney, parseMoney } from "../../format";
import { useLoad } from "../../load";

const props = defineProps<{ restaurantId: string }>();
const { data, error, load } = useLoad(() =>
  call(
    api.GET("/api/restaurants/{id}/menu", {
      params: { path: { id: props.restaurantId } },
    }),
  ),
);

interface Form {
  kind: "category" | "dish";
  /** None: a new one. */
  id?: string;
  categoryId?: string;
  name: string;
  description: string;
  price: string;
  available: boolean;
  position: number;
}
const form = ref<Form | null>(null);
const deleting = ref(false);
const saving = ref(false);
const failed = shallowRef<unknown>(null);
const fields = computed(() =>
  failed.value instanceof Problem ? failed.value.fields : {},
);

const next = (positions: { position: number }[]) =>
  Math.min(1000, Math.max(0, ...positions.map((one) => one.position + 1)));

function openCategory(category?: MenuSection) {
  open({
    kind: "category",
    ...(category && { id: category.id }),
    name: category?.name ?? "",
    description: "",
    price: "",
    available: true,
    position: category?.position ?? next(data.value?.categories ?? []),
  });
}

function openDish(category: MenuSection, dish?: MenuDish) {
  open({
    kind: "dish",
    ...(dish && { id: dish.id }),
    categoryId: category.id,
    name: dish?.name ?? "",
    description: dish?.description ?? "",
    price: dish ? (dish.priceCents / 100).toFixed(2) : "",
    available: dish?.available ?? true,
    position: dish?.position ?? next(category.dishes),
  });
}

function open(value: Form) {
  failed.value = null;
  deleting.value = false;
  form.value = value;
}

async function attempt(action: () => Promise<unknown>) {
  failed.value = null;
  saving.value = true;
  try {
    await action();
    form.value = null;
    await load();
  } catch (problem) {
    failed.value = problem;
  } finally {
    saving.value = false;
  }
}

function save(value: Form) {
  const name = value.name.trim();
  const position = value.position;
  const params = (id: string) => ({ path: { id } });
  if (value.kind === "category") {
    const body = { name, position };
    return attempt(() =>
      value.id
        ? call(
            api.PUT("/api/admin/categories/{id}", {
              params: params(value.id),
              body,
            }),
          )
        : call(
            api.POST("/api/admin/restaurants/{id}/categories", {
              params: params(props.restaurantId),
              body,
            }),
          ),
    );
  }
  const priceCents = parseMoney(value.price);
  if (priceCents === null) {
    failed.value = new Problem(400, undefined, {
      priceCents: ["A price looks like 7.80."],
    });
    return;
  }
  const body = {
    name,
    position,
    priceCents,
    description: value.description.trim(),
    available: value.available,
  };
  return attempt(() =>
    value.id
      ? call(
          api.PUT("/api/admin/dishes/{id}", { params: params(value.id), body }),
        )
      : call(
          api.POST("/api/admin/categories/{id}/dishes", {
            params: params(value.categoryId ?? ""),
            body,
          }),
        ),
  );
}

const remove = (kind: Form["kind"], id: string) =>
  attempt(() => {
    const options = { params: { path: { id } } };
    return kind === "category"
      ? call(api.DELETE("/api/admin/categories/{id}", options))
      : call(api.DELETE("/api/admin/dishes/{id}", options));
  });

void load();
</script>

<template>
  <h2 class="mb-4">Menu</h2>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <template v-if="data">
    <v-card v-for="category in data.categories" :key="category.id" class="mb-4">
      <v-card-text>
        <div class="d-flex flex-wrap align-center ga-2 mb-2">
          <h3 class="flex-grow-1">{{ category.name }}</h3>
          <v-btn variant="text" @click="openCategory(category)">Change</v-btn>
          <v-btn variant="tonal" @click="openDish(category)">Add a dish</v-btn>
        </div>
        <ul class="dishes">
          <li v-for="dish in category.dishes" :key="dish.id">
            <span
              >{{ dish.name }}
              <em v-if="!dish.available" class="muted">sold out</em></span
            >
            <span class="money">{{ formatMoney(dish.priceCents) }}</span>
            <v-btn
              size="small"
              variant="text"
              :aria-label="`Change ${dish.name}`"
              @click="openDish(category, dish)"
              >Change</v-btn
            >
          </li>
        </ul>
      </v-card-text>
    </v-card>
    <v-btn color="primary" variant="tonal" @click="openCategory()"
      >Add a category</v-btn
    >
  </template>

  <v-dialog
    :model-value="form !== null"
    max-width="480"
    @update:model-value="form = null"
  >
    <v-card v-if="form" :title="`${form.id ? 'Change' : 'New'} ${form.kind}`">
      <form @submit.prevent="save(form)">
        <v-card-text>
          <v-text-field
            v-model="form.name"
            label="Name"
            maxlength="100"
            required
            :error-messages="fields['name'] ?? []"
          />
          <template v-if="form.kind === 'dish'">
            <v-text-field
              v-model="form.description"
              label="Description"
              maxlength="500"
              :error-messages="fields['description'] ?? []"
            />
            <v-text-field
              v-model="form.price"
              label="Price (€)"
              inputmode="decimal"
              required
              :error-messages="fields['priceCents'] ?? []"
            />
            <v-switch
              v-model="form.available"
              label="Available"
              color="primary"
              hide-details
            />
          </template>
          <v-text-field
            v-model.number="form.position"
            label="Position on the menu"
            type="number"
            min="0"
            max="1000"
            required
            :error-messages="fields['position'] ?? []"
          />
          <ErrorNote v-if="failed" :error="failed" />
        </v-card-text>
        <v-card-actions>
          <template v-if="form.id">
            <v-btn
              v-if="!deleting"
              color="error"
              variant="text"
              @click="deleting = true"
              >Delete</v-btn
            >
            <v-btn
              v-else
              color="error"
              :loading="saving"
              @click="remove(form.kind, form.id)"
              >Really delete</v-btn
            >
          </template>
          <v-spacer />
          <v-btn variant="text" @click="form = null">Cancel</v-btn>
          <v-btn type="submit" color="primary" :loading="saving">Save</v-btn>
        </v-card-actions>
      </form>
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
  grid-template-columns: 1fr auto auto;
  align-items: center;
  gap: 1rem;
}
</style>
