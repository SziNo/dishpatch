<script setup lang="ts">
import { shallowRef } from "vue";
import { useRouter } from "vue-router";
import { useAuth } from "../stores/auth";

const auth = useAuth();
const router = useRouter();
const failed = shallowRef(false);

auth
  .finishSignIn()
  .then((page) => router.replace(page))
  .catch(() => {
    // An old link, a second click, or a wrong clock. The reason helps nobody here.
    failed.value = true;
  });
</script>

<template>
  <v-alert v-if="failed" type="error" role="alert" class="my-6">
    The sign-in did not work.
    <template #append>
      <v-btn variant="text" @click="auth.signIn('/')">Try again</v-btn>
    </template>
  </v-alert>
  <v-progress-linear
    v-else
    indeterminate
    color="primary"
    aria-label="Signing in"
  />
</template>
