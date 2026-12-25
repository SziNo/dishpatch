<script setup lang="ts">
import { onScopeDispose } from "vue";
import { api, call } from "../../api/client";
import ErrorNote from "../../components/ErrorNote.vue";
import { statusText } from "../../format";
import { useLoad } from "../../load";

const { data, error, load } = useLoad(() =>
  call(api.GET("/api/admin/overview")),
);
const timer = setInterval(() => void load(), 10_000);
onScopeDispose(() => {
  clearInterval(timer);
});
void load();
</script>

<template>
  <ErrorNote v-if="error" :error="error" retry @retry="load" />
  <div v-if="data" class="tables">
    <v-card>
      <v-card-text>
        <h2 class="mb-3">Orders of the last 24 hours</h2>
        <table>
          <tbody>
            <tr v-for="row in data.statuses" :key="row.status">
              <th scope="row">{{ statusText[row.status] }}</th>
              <td>{{ row.orders }}</td>
            </tr>
          </tbody>
        </table>
      </v-card-text>
    </v-card>
    <v-card>
      <v-card-text>
        <h2 class="mb-3">Queues</h2>
        <p v-if="data.queues.length === 0">No queue answers now.</p>
        <table v-else>
          <thead>
            <tr>
              <th scope="col">Queue</th>
              <th scope="col">Waiting</th>
              <th scope="col">In work</th>
              <th scope="col">Failed</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="queue in data.queues" :key="queue.queue">
              <th scope="row">{{ queue.queue }}</th>
              <td>{{ queue.waiting }}</td>
              <td>{{ queue.inFlight }}</td>
              <td :class="{ 'text-error': (queue.deadLetters ?? 0) > 0 }">
                {{ queue.deadLetters ?? "?" }}
              </td>
            </tr>
          </tbody>
        </table>
      </v-card-text>
    </v-card>
  </div>
</template>

<style scoped>
.tables {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr));
  gap: 1rem;
  align-items: start;
}

table {
  width: 100%;
  border-collapse: collapse;
}

th {
  text-align: start;
  font-weight: normal;
  padding-block: 0.35rem;
}

td,
thead th:not(:first-child) {
  text-align: end;
  font-variant-numeric: tabular-nums;
}
</style>
