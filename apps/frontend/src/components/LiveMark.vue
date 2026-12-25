<script setup lang="ts">
import { connected } from "../live";
</script>

<template>
  <span class="mark muted" role="status">
    <span class="dot" :class="{ on: connected }" />
    {{ connected ? "Live" : "Updates every few seconds" }}
  </span>
</template>

<style scoped>
.mark {
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  font-size: 0.875rem;
}

.dot {
  width: 0.55rem;
  height: 0.55rem;
  border-radius: 50%;
  background: rgb(var(--v-theme-accent));
}

.on {
  background: rgb(var(--v-theme-success));
}
</style>
