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

const chosen = profiles[name];

/** How much more, or fewer, visitors than the profile says. The dataset gives each run another number. */
const factor = Number(__ENV.DISHPATCH_LOAD_FACTOR || 1);
if (!(factor >= 0.2 && factor <= 3)) {
  throw new Error("DISHPATCH_LOAD_FACTOR must be from 0.2 to 3");
}

/** A profile keeps its shape when it is made shorter or longer. */
export const minutes = Number(__ENV.DISHPATCH_LOAD_MINUTES || chosen.minutes);
if (!(minutes > 0 && minutes <= 43200)) {
  throw new Error(
    "DISHPATCH_LOAD_MINUTES must be more than 0, at most 43200 (30 days)",
  );
}

/** Only for a profile with hours: how long a day is, and at which hour the load begins. */
const dayMinutes = Number(__ENV.DISHPATCH_LOAD_DAY_MINUTES || 60);
const startHour = Number(__ENV.DISHPATCH_LOAD_START_HOUR || 0);
if (!(dayMinutes >= 5 && dayMinutes <= 1440)) {
  throw new Error("DISHPATCH_LOAD_DAY_MINUTES must be from 5 to 1440");
}
if (!(Number.isInteger(startHour) && startHour >= 0 && startHour < 24)) {
  throw new Error("DISHPATCH_LOAD_START_HOUR must be a whole number, 0 to 23");
}

/** The visitors in a second, some minutes after the start: a straight line from one full hour to the next. */
function atMinute(hours, minute) {
  const hour = startHour + (minute * 24) / dayMinutes;
  const [before, after] = [0, 1].map((n) => hours[(Math.floor(hour) + n) % 24]);
  return before + (after - before) * (hour % 1);
}

function stagesOf({ browse, hours }) {
  if (!hours) return browse;
  const stages = [{ perSecond: atMinute(hours, 0), share: 0 }];
  const hour = dayMinutes / 24;
  for (let from = 0; from < minutes; from += hour) {
    const to = Math.min(from + hour, minutes);
    stages.push({
      perSecond: atMinute(hours, to),
      share: (to - from) / minutes,
    });
  }
  return stages;
}

export const profile = {
  ...chosen,
  browse: stagesOf(chosen).map((stage) => ({
    ...stage,
    perSecond: Math.max(1, Math.round(stage.perSecond * factor)), // k6 takes whole numbers only
  })),
};

/** How long a customer waits now, compared with the busiest hour: at night there are fewer orders too. */
export const quiet = (startedAt) =>
  chosen.hours
    ? Math.min(
        15,
        Math.max(...chosen.hours) /
          atMinute(chosen.hours, (Date.now() - startedAt) / 60_000),
      )
    : 1;
