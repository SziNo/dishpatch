import "vuetify/styles";
import type { App } from "vue";
import { createVuetify } from "vuetify";
import { aliases, mdi } from "vuetify/iconsets/mdi-svg";

const vuetify = createVuetify({
  icons: { defaultSet: "mdi", aliases, sets: { mdi } },
  theme: {
    defaultTheme: "dishpatch",
    themes: {
      dishpatch: {
        dark: false,
        colors: {
          background: "#faf6ef",
          surface: "#ffffff",
          primary: "#1f4d3a",
          secondary: "#9a5b00",
          accent: "#f3b24c",
          error: "#b3261e",
          success: "#2e6b3f",
          info: "#2b5f8a",
          warning: "#8a5300",
        },
      },
    },
  },
  defaults: {
    VCard: { rounded: "lg", elevation: 0, border: true },
    VBtn: { rounded: "lg", variant: "flat" },
    VTextField: { variant: "outlined", color: "primary" },
    VTextarea: { variant: "outlined", color: "primary" },
    VSelect: { variant: "outlined", color: "primary" },
    VAlert: { variant: "tonal", rounded: "lg" },
  },
});

/**
 * Vuetify writes its theme (the colours) into a <style> element, which a strict CSP refuses, and a
 * static page has no nonce for it. When the app has a head manager, Vuetify gives the text to that
 * instead. This one makes a style sheet object of it, which is no inline style for the CSP.
 */
export function installVuetify(app: App) {
  const sheet = new CSSStyleSheet();
  const show = (read: () => { style: { textContent: string }[] }) => {
    sheet.replaceSync(
      read()
        .style.map((style) => style.textContent)
        .join("\n"),
    );
  };
  document.adoptedStyleSheets.push(sheet);
  app.provide("usehead", {
    push(read: Parameters<typeof show>[0]) {
      show(read);
      return { patch: show };
    },
  });
  app.use(vuetify);
}
