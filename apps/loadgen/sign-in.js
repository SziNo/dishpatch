import crypto from "k6/crypto";
import http from "k6/http";
import { sleep } from "k6";
import { api, password, redirect } from "./settings.js";

let current;

/**
 * An access token, by the way of a browser: the code flow with PKCE, and the provider's own form.
 * So the load generator needs no special client, and no way in that real users do not have.
 */
export function tokenOf(user) {
  if (current?.user !== user || Date.now() > current.until) {
    try {
      current = signIn(user);
    } catch (error) {
      sleep(5); // somebody who cannot sign in does not try a hundred times a second
      throw error;
    }
  }
  return current.token;
}

function signIn(user) {
  const config = http.get(`${api}/api/config`, {
    tags: { name: "/api/config" },
  });
  const { issuer, clientId, scope } = config.json("oidc");
  const tags = { name: "sign-in" };
  const { authorization_endpoint, token_endpoint } = http
    .get(`${issuer}/.well-known/openid-configuration`, { tags })
    .json();

  const verifier = hex(crypto.randomBytes(32));
  const query = {
    response_type: "code",
    client_id: clientId,
    scope,
    redirect_uri: redirect,
    code_challenge_method: "S256",
    code_challenge: crypto.sha256(verifier, "base64rawurl"),
  };
  http.cookieJar().clear(issuer); // a new visit: otherwise the provider skips the form
  const form = http.get(`${authorization_endpoint}?${encode(query)}`, { tags });
  const answer = form.submitForm({
    formSelector: "form",
    fields: { username: user, password },
    params: { redirects: 0, tags },
  });
  const code = /[?&]code=([^&]+)/.exec(answer.headers["Location"] ?? "")?.[1];
  if (!code) {
    throw new Error(`the sign-in failed with status ${answer.status}`);
  }

  const tokens = http.post(
    token_endpoint,
    {
      grant_type: "authorization_code",
      client_id: clientId,
      code: decodeURIComponent(code),
      redirect_uri: redirect,
      code_verifier: verifier,
    },
    { tags },
  );
  return {
    user,
    token: tokens.json("access_token"),
    until: Date.now() + tokens.json("expires_in") * 800, // a fifth of its life is left
  };
}

const hex = (buffer) =>
  [...new Uint8Array(buffer)]
    .map((byte) => byte.toString(16).padStart(2, "0"))
    .join("");

const encode = (query) =>
  Object.entries(query)
    .map((pair) => pair.map(encodeURIComponent).join("="))
    .join("&");
