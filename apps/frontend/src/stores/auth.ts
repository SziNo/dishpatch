import { UserManager, WebStorageStateStore, type User } from "oidc-client-ts";
import { defineStore } from "pinia";
import { computed, ref, shallowRef } from "vue";
import { api, call, useToken } from "../api/client";
import type { Me } from "../api/schema";

/** Only a path of this app: whatever is in the state, nobody is sent to another site. */
export const safePath = (path: unknown) =>
  typeof path === "string" &&
  path.startsWith("/") &&
  !path.startsWith("//") &&
  !path.includes("\\")
    ? path
    : "/";

export const useAuth = defineStore("auth", () => {
  const user = shallowRef<User | null>(null);
  const me = ref<Me | null>(null);
  let manager: Promise<UserManager> | undefined;

  const signedIn = computed(() => user.value !== null);
  const isStaff = computed(() => me.value?.roles.includes("staff") ?? false);
  const isAdmin = computed(() => me.value?.roles.includes("admin") ?? false);

  /** The build is the same everywhere, so the API tells who the identity provider is. */
  async function create() {
    const { oidc } = await call(api.GET("/api/config"));
    const created = new UserManager({
      authority: oidc.issuer,
      client_id: oidc.clientId,
      scope: oidc.scope,
      redirect_uri: `${window.location.origin}/signed-in`,
      post_logout_redirect_uri: `${window.location.origin}/`,
      // Gone with the tab. The strict CSP is what keeps foreign scripts away from it.
      userStore: new WebStorageStateStore({ store: window.sessionStorage }),
      automaticSilentRenew: true,
    });
    created.events.addUserLoaded((loaded) => {
      user.value = loaded;
    });
    created.events.addUserUnloaded(forget);
    created.events.addAccessTokenExpired(() => {
      void created.removeUser();
    });
    return created;
  }

  function ready() {
    manager ??= create().catch((error: unknown) => {
      manager = undefined; // the next try starts again
      throw error;
    });
    return manager;
  }

  function forget() {
    user.value = null;
    me.value = null;
  }

  async function loadMe() {
    me.value = await call(api.GET("/api/me"));
  }

  /** At the start of the app: a reload keeps the person signed in. */
  async function restore() {
    const stored = await (await ready()).getUser();
    if (stored && !stored.expired) {
      user.value = stored;
      await loadMe();
    }
  }

  async function signIn(returnTo: string) {
    await (await ready()).signinRedirect({ state: returnTo });
  }

  /** Back from the identity provider. Answers with the page the person came from. */
  async function finishSignIn() {
    const loaded = await (await ready()).signinRedirectCallback();
    user.value = loaded;
    await loadMe();
    return safePath(loaded.state);
  }

  async function signOut() {
    const current = await ready();
    // Cognito wants these two; the others ignore them.
    await current.signoutRedirect({
      extraQueryParams: {
        client_id: current.settings.client_id,
        logout_uri: `${window.location.origin}/`,
      },
    });
  }

  useToken(
    () => user.value?.access_token,
    () => {
      forget();
      void ready().then((current) => current.removeUser());
    },
  );

  return {
    user,
    me,
    signedIn,
    isStaff,
    isAdmin,
    restore,
    signIn,
    finishSignIn,
    signOut,
  };
});
