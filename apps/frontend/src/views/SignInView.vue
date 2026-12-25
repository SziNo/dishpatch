<script setup lang="ts">
import { shallowRef } from "vue";
import { useRoute } from "vue-router";
import { safePath, useAuth } from "../stores/auth";

/** Shown when the way to the identity provider failed. */
const auth = useAuth();
const route = useRoute();
const trying = shallowRef(false);

async function again() {
  trying.value = true;
  try {
    await auth.signIn(safePath(route.query["to"]));
  } catch {
    trying.value = false; // the message is still there
  }
}
</script>

<template>
  <h1 class="mt-4">Please sign in</h1>
  <v-progress-linear
    v-if="trying"
    indeterminate
    color="primary"
    aria-label="Signing in"
  />
  <v-alert v-else type="error" role="alert" class="my-4">
    The sign-in is not available at the moment.
    <template #append>
      <v-btn variant="text" @click="again">Try again</v-btn>
    </template>
  </v-alert>
</template>
