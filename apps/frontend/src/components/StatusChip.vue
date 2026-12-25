<script setup lang="ts">
import { computed } from "vue";
import type { OrderStatus } from "../api/schema";
import { statusText } from "../format";

const props = defineProps<{ status: OrderStatus }>();
const color = computed(() => {
  switch (props.status) {
    case "Delivered":
      return "success";
    case "PaymentFailed":
    case "Rejected":
      return "error";
    default:
      return "secondary";
  }
});
</script>

<template>
  <v-chip :color="color" size="small">{{ statusText[status] }}</v-chip>
</template>
