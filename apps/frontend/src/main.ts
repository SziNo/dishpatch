import { createPinia } from "pinia";
import { createApp } from "vue";
import App from "./App.vue";
import { router } from "./router";
import { useAuth } from "./stores/auth";
import "./style.css";
import { installVuetify } from "./vuetify";

const app = createApp(App).use(createPinia());

installVuetify(app);

// Before the router: its first decision needs to know who is signed in. Without the API the page
// still opens, and says what is wrong.
await useAuth()
  .restore()
  .catch(() => undefined);
app.use(router).mount("#app");
