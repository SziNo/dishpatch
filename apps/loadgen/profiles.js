// browse: visitors who arrive in each second; "share" is the part of the whole time that a stage takes.
// pause: how long a customer thinks before the next order, in seconds.
// live: open live connections.
export const profiles = {
  /** Does everything work? The only profile that can fail. */
  smoke: {
    minutes: 0.5,
    browse: [{ perSecond: 2, share: 1 }],
    pause: 3,
    live: 2,
    strict: true,
  },
  /** An ordinary afternoon: the background for most incidents. */
  steady: {
    minutes: 10,
    browse: [{ perSecond: 5, share: 1 }],
    pause: 5,
    live: 10,
  },
  /** Lunch: slowly up, a long top, slowly down. */
  rush: {
    minutes: 10,
    browse: [
      { perSecond: 5, share: 0.1 },
      { perSecond: 40, share: 0.3 },
      { perSecond: 40, share: 0.4 },
      { perSecond: 5, share: 0.2 },
    ],
    pause: 1,
    live: 30,
  },
  /** An advertisement on television: ten times as many people from one moment to the next. */
  spike: {
    minutes: 4,
    browse: [
      { perSecond: 8, share: 0.3 },
      { perSecond: 80, share: 0.02 },
      { perSecond: 80, share: 0.33 },
      { perSecond: 8, share: 0.02 },
      { perSecond: 8, share: 0.33 },
    ],
    pause: 2,
    live: 20,
  },
  /**
   * A whole day, quicker: DISHPATCH_LOAD_DAY_MINUTES long. When the load lasts longer, the next day follows.
   * hours: visitors in a second at each full hour. The night is quiet, and there are two tops: lunch and dinner.
   */
  day: {
    minutes: 60,
    hours: [
      2, 1, 1, 1, 1, 1, 2, 3, 5, 6, 8, 18, 30, 20, 8, 6, 8, 18, 36, 40, 28, 14,
      7, 4,
    ],
    pause: 1,
    live: 20,
  },
};
