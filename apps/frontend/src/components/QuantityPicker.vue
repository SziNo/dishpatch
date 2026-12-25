<script setup lang="ts">
import { mdiMinus, mdiPlus } from "@mdi/js";

defineProps<{ name: string; quantity: number; busy: boolean }>();
const emit = defineEmits<{ change: [quantity: number] }>();
</script>

<template>
  <div
    class="d-inline-flex align-center"
    role="group"
    :aria-label="`Quantity of ${name}`"
  >
    <v-btn
      :icon="mdiMinus"
      size="small"
      variant="tonal"
      :disabled="busy"
      :aria-label="quantity === 1 ? `Remove ${name}` : `One ${name} less`"
      @click="emit('change', quantity - 1)"
    />
    <span class="quantity" aria-live="polite">{{ quantity }}</span>
    <v-btn
      :icon="mdiPlus"
      size="small"
      variant="tonal"
      :disabled="busy || quantity >= 99"
      :aria-label="`One ${name} more`"
      @click="emit('change', quantity + 1)"
    />
  </div>
</template>

<style scoped>
.quantity {
  min-width: 2.25rem;
  text-align: center;
  font-variant-numeric: tabular-nums;
}
</style>
