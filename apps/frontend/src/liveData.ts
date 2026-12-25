import { onScopeDispose, watch } from "vue";
import { connected, onLive, type OrderChanged } from "./live";

/** With a live connection: only in case a message was lost. The board also needs it once a minute. */
const quiet = () => 55_000;
/** Without one. Not the same for everybody, so the browsers do not ask in step. */
const polling = () => 4_000 + Math.random() * 2_000;

/**
 * Reads the page's data now, on every change that matters, and from time to time.
 * It stops when "active" says that nothing can change any more.
 */
export function useLiveData(
  load: () => Promise<void>,
  matters: (change: OrderChanged) => boolean = () => true,
  active: () => boolean = () => true,
) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let running = false;
  let wanted = false;
  let gone = false;

  async function refresh() {
    if (running) {
      wanted = true; // the answer on its way may be older than this change
      return;
    }
    running = true;
    do {
      wanted = false;
      await load();
    } while (wanted as boolean);
    running = false;
    schedule();
  }

  function schedule() {
    clearTimeout(timer);
    if (!gone && active()) {
      timer = setTimeout(
        () => void refresh(),
        connected.value ? quiet() : polling(),
      );
    }
  }

  const forget = onLive(
    () => void refresh(),
    (change) => {
      if (matters(change)) {
        void refresh();
      }
    },
  );
  watch(connected, schedule);
  // A browser slows the timers of a hidden page down.
  const seen = () => {
    if (!document.hidden && active()) {
      void refresh();
    }
  };
  document.addEventListener("visibilitychange", seen);
  onScopeDispose(() => {
    gone = true;
    clearTimeout(timer);
    forget();
    document.removeEventListener("visibilitychange", seen);
  });

  void refresh();
  return refresh;
}
