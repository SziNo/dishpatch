import { createRouter, createWebHistory } from "vue-router";
import { useAuth } from "./stores/auth";

declare module "vue-router" {
  interface RouteMeta {
    signedIn?: true;
    role?: "staff" | "admin";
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
      path: "/board",
      component: () => import("./views/BoardView.vue"),
      meta: { title: "Order board", signedIn: true, role: "staff" },
    },
    {
      path: "/admin",
      component: () => import("./views/admin/AdminLayout.vue"),
      meta: { title: "Admin", signedIn: true, role: "admin" },
      children: [
        {
          path: "",
          component: () => import("./views/admin/OverviewView.vue"),
        },
        {
          path: "restaurants",
          component: () => import("./views/admin/RestaurantsView.vue"),
        },
        {
          path: "restaurants/new",
          component: () => import("./views/admin/RestaurantView.vue"),
        },
        {
          path: "restaurants/:id",
          component: () => import("./views/admin/RestaurantView.vue"),
          props: true,
        },
        {
          path: "users",
          component: () => import("./views/admin/UsersView.vue"),
        },
      ],
    },
    {
      path: "/sign-in",
      component: () => import("./views/SignInView.vue"),
      meta: { title: "Sign in" },
    },
    {
      path: "/no-access",
      component: () => import("./views/NoAccessView.vue"),
      meta: { title: "No access" },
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
  if (!to.meta.signedIn) {
    return true;
  }
  if (!auth.signedIn) {
    try {
      await auth.signIn(to.fullPath);
      return false; // the browser is on its way to the identity provider
    } catch {
      return { path: "/sign-in", query: { to: to.fullPath } }; // not an empty page
    }
  }
  // Only so that nobody lands on an empty page; the API decides who may do what.
  const { role } = to.meta;
  return !role || auth.me?.roles.includes(role) ? true : "/no-access";
});

router.afterEach((to) => {
  document.title = `${to.meta.title} · Dishpatch`;
});
