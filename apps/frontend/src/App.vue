<script setup lang="ts">
import { mdiAccountCircleOutline, mdiCartOutline } from "@mdi/js";
import { shallowRef, watch } from "vue";
import { useRoute } from "vue-router";
import ErrorNote from "./components/ErrorNote.vue";
import { useAuth } from "./stores/auth";
import { useCart } from "./stores/cart";

const auth = useAuth();
const cart = useCart();
const route = useRoute();
const error = shallowRef<unknown>(null);

watch(
  () => auth.signedIn,
  (signedIn) => {
    cart.forget();
    if (signedIn) {
      cart.load().catch(() => undefined); // the checkout page asks again, and shows the problem
    }
  },
  { immediate: true },
);

async function attempt(action: () => Promise<void>) {
  error.value = null;
  try {
    await action();
  } catch (problem) {
    error.value = problem;
  }
}
</script>

<template>
  <v-app>
    <v-app-bar flat color="primary">
      <v-app-bar-title>
        <router-link to="/" class="brand">Dishpatch</router-link>
      </v-app-bar-title>
      <template v-if="auth.signedIn">
        <v-btn to="/orders" variant="text">My orders</v-btn>
        <v-btn
          to="/checkout"
          variant="text"
          :aria-label="`Cart, ${cart.count} dishes`"
        >
          <v-badge
            :content="cart.count"
            :model-value="cart.count > 0"
            color="accent"
          >
            <v-icon :icon="mdiCartOutline" size="large" />
          </v-badge>
        </v-btn>
        <v-menu>
          <template #activator="{ props }">
            <v-btn
              v-bind="props"
              :icon="mdiAccountCircleOutline"
              aria-label="Account"
            />
          </template>
          <v-list>
            <v-list-item
              :title="auth.me?.displayName ?? ''"
              :subtitle="auth.me?.restaurant?.name ?? ''"
            />
            <v-list-item title="Sign out" @click="attempt(auth.signOut)" />
          </v-list>
        </v-menu>
      </template>
      <v-btn
        v-else
        variant="text"
        @click="attempt(() => auth.signIn(route.fullPath))"
        >Sign in</v-btn
      >
    </v-app-bar>
    <v-main>
      <v-container max-width="1080">
        <ErrorNote v-if="error" :error="error" />
        <router-view />
      </v-container>
    </v-main>
    <v-footer
      app
      absolute
      color="transparent"
      class="muted text-body-small justify-center"
    >
      A demo: no real food, no real payments.
    </v-footer>
  </v-app>
</template>

<style scoped>
.brand {
  color: inherit;
  text-decoration: none;
  font-family: Georgia, "Iowan Old Style", serif;
  font-size: 1.4rem;
}
</style>
