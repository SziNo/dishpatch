import { ref, shallowRef, type Ref } from "vue";

/** Data that a page reads from the API: the last good answer, and what went wrong since. */
export function useLoad<T>(read: () => Promise<T>) {
  const data = shallowRef<T | null>(null) as Ref<T | null>;
  const error = shallowRef<unknown>(null);
  const loading = ref(false);
  let latest = 0;

  async function load() {
    const mine = ++latest;
    loading.value = true;
    try {
      const answer = await read();
      if (mine === latest) {
        data.value = answer;
        error.value = null;
      }
    } catch (problem) {
      if (mine === latest) {
        error.value = problem;
      }
    } finally {
      if (mine === latest) {
        loading.value = false;
      }
    }
  }

  return { data, error, loading, load };
}
