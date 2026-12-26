# CacheHitRateLow

Less than half of the menus come from Valkey. The database does the work instead.

## Look at

- `dishpatch_cache_operations_total` by `operation` and `result`: errors, or misses?
- Is Valkey up, and is its memory full?
- Did an admin change many menus just now? Each change removes one from the cache.

## Usual causes

- Valkey is away or slow.
- The API was started again and the cache was empty (it fills within minutes).
- A change that goes around the cache.

## What to do

- Alone it is no emergency: the menus still come, from the database. Watch the pool and the latency.
- Bring Valkey back, or take back the change.
