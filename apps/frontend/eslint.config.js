import {
  defineConfigWithVueTs,
  vueTsConfigs,
} from "@vue/eslint-config-typescript";
import vue from "eslint-plugin-vue";

export default defineConfigWithVueTs(
  {
    ignores: [
      "dist",
      "src/api/schema.d.ts",
      "playwright-report",
      "test-results",
    ],
  },
  vue.configs["flat/recommended"],
  vueTsConfigs.strictTypeChecked,
  {
    rules: {
      // Prettier decides about the form.
      "vue/max-attributes-per-line": "off",
      "vue/singleline-html-element-content-newline": "off",
      "vue/html-self-closing": "off",
      "vue/html-indent": "off",
      "vue/html-closing-bracket-newline": "off",
      "vue/multiline-html-element-content-newline": "off",
      // Vuetify's slots have names like "item.name".
      "vue/valid-v-slot": ["error", { allowModifiers: true }],
      // Text from people is only ever shown as text.
      "vue/no-v-html": "error",
      "@typescript-eslint/restrict-template-expressions": [
        "error",
        { allowNumber: true },
      ],
    },
  },
);
