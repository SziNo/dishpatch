// The simulated customers. The profile (profiles.js) says how many there are, and for how long.
import { browse } from "./browse.js";
import { order } from "./order.js";
import { live } from "./live.js";
import { customers, minutes, profile } from "./settings.js";

export { browse, live, order };

const seconds = (share) => `${Math.max(1, Math.round(minutes * 60 * share))}s`;

// A cart belongs to one customer, so each customer is one virtual user: two would empty each
// other's cart, and the errors would be the load generator's own.
const orders = customers.map((customer) => [
  `order_${customer.replaceAll("-", "_")}`,
  {
    executor: "constant-vus",
    exec: "order",
    vus: 1,
    duration: seconds(1),
    gracefulStop: "20s",
    env: { CUSTOMER: customer },
  },
]);

export const options = {
  scenarios: {
    // Arrivals, not a number of users: real people do not wait for others when the site is slow.
    browse: {
      executor: "ramping-arrival-rate",
      exec: "browse",
      startRate: profile.browse[0].perSecond,
      timeUnit: "1s",
      preAllocatedVUs: 200, // enough for 80 a second: making new ones in the middle loses arrivals
      maxVUs: 300,
      stages: profile.browse
        .filter((stage) => stage.share > 0)
        .map((stage) => ({
          target: stage.perSecond,
          duration: seconds(stage.share),
        })),
      gracefulStop: "20s",
    },
    live: {
      executor: "constant-vus",
      exec: "live",
      vus: profile.live,
      duration: seconds(1),
      gracefulStop: "5s",
    },
    ...Object.fromEntries(orders),
  },
  // Only the smoke profile judges. Under a fault, failures are what we want to see.
  thresholds: profile.strict
    ? {
        checks: ["rate==1"],
        orders_placed: ["count>0"],
        live_messages: ["count>0"],
      }
    : {},
  summaryTrendStats: ["med", "p(95)", "p(99)", "max"],
  userAgent: "dishpatch-loadgen",
};
