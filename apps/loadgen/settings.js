import { profiles } from "./profiles.js";

export const api = __ENV.DISHPATCH_LOAD_URL || "http://localhost:8080";

/** The address that the identity provider lets a sign-in return to. */
export const redirect =
  __ENV.DISHPATCH_LOAD_REDIRECT_URL || "http://localhost:5173/signed-in";

export const password = __ENV.DISHPATCH_LOAD_PASSWORD || "dishpatch";

export const customers = (
  __ENV.DISHPATCH_LOAD_CUSTOMERS ||
  "customer-1,customer-2,customer-3,customer-4,customer-5"
).split(",");

/** A dish that one order in five is for. The fault kitchen.poison needs one that is really ordered. */
export const favourite = __ENV.DISHPATCH_LOAD_FAVOURITE_DISH;

const name = __ENV.DISHPATCH_LOAD_PROFILE || "smoke";
if (!Object.hasOwn(profiles, name)) {
  throw new Error(
    `DISHPATCH_LOAD_PROFILE must be one of ${Object.keys(profiles).join(", ")}`,
  );
}
export const profile = profiles[name];

/** A profile keeps its shape when it is made shorter or longer. */
export const minutes = Number(__ENV.DISHPATCH_LOAD_MINUTES || profile.minutes);
if (!(minutes > 0 && minutes <= 720)) {
  throw new Error("DISHPATCH_LOAD_MINUTES must be more than 0, at most 720");
}
