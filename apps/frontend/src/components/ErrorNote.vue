<script setup lang="ts">
import { messageFor } from "../messages";

defineProps<{ error: unknown; retry?: boolean }>();
const emit = defineEmits<{ retry: [] }>();
</script>

<template>
  <v-alert type="error" role="alert" class="my-4">
    {{ messageFor(error) }}
    <template v-if="retry" #append>
      <v-btn variant="text" @click="emit('retry')">Try again</v-btn>
    </template>
  </v-alert>
</template>
