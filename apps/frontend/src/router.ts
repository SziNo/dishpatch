import { createRouter, createWebHistory } from "vue-router";
import { useAuth } from "./stores/auth";

declare module "vue-router" {
  interface RouteMeta {
    signedIn?: true;
    title: string;
  }
}

export const router = createRouter({
  history: createWebHistory(),
  // Its replacement is still under vue-router/experimental.
  // eslint-disable-next-line @typescript-eslint/no-deprecated
  scrollBehavior: (_to, _from, saved) => saved ?? { top: 0 },
  routes: [
    {
      path: "/",
      component: () => import("./views/RestaurantsView.vue"),
      meta: { title: "Restaurants" },
    },
    {
      path: "/restaurants/:id",
      component: () => import("./views/MenuView.vue"),
      props: true,
      meta: { title: "Menu" },
    },
    {
      path: "/checkout",
      component: () => import("./views/CheckoutView.vue"),
      meta: { title: "Checkout", signedIn: true },
    },
    {
      path: "/orders",
      component: () => import("./views/OrdersView.vue"),
      meta: { title: "My orders", signedIn: true },
    },
    {
      path: "/orders/:id",
      component: () => import("./views/OrderView.vue"),
      props: true,
      meta: { title: "Order", signedIn: true },
    },
    {
      path: "/signed-in",
      component: () => import("./views/SignedInView.vue"),
      meta: { title: "Signing in" },
    },
    {
      path: "/:path(.*)*",
      component: () => import("./views/NotFoundView.vue"),
      meta: { title: "Not found" },
    },
  ],
});

router.beforeEach(async (to) => {
  const auth = useAuth();
  if (!to.meta.signedIn || auth.signedIn) {
    return true;
  }
  await auth.signIn(to.fullPath);
  return false; // the browser is on its way to the identity provider
});

router.afterEach((to) => {
  document.title = `${to.meta.title} · Dishpatch`;
});
