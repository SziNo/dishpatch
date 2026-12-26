# Releases that are bad on purpose

A fault from the fault file leaves the version as it is. A real bad release does not: another image runs, `dishpatch_build_info` shows another version, and the deploy **is** the cause. So such a release
is a patch here, and an image of its own. It is not in the normal code, and no setting can switch it on.

```bash
scripts/build-release.sh 0.2.0                 # from apps/: the image dishpatch-api:0.2.0
scripts/incident.py release:0.2.0 --old-orders 70000 --alerts
```

| Version | Service | What its authors wanted                              | What is wrong                                                                                                                                          |
| ------- | ------- | ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `0.2.0` | `api`   | the most popular dish of each restaurant in the list | one query for each restaurant and one for each dish (87 of them), each through the whole table of order lines. With one grouped query it would be fine |

- **It is slow only with data.** On a new stack without orders the list takes 54 milliseconds instead of 3, and nobody notices, as on the developer's machine that such a change comes from. `scripts/old-orders.sql` makes two months of orders;
  on the platform the load generator makes them in some days.
- The tables do not change, so both versions work with the same database, next to each other too, and a rollback is safe.
- **On the platform:** push the image with its version as the tag, and change the tag in a commit, as with every release. The rollback is the revert.
- **When the patch does not fit any more**, the CI says so. Copy `apps/`, make the change of the table by hand, and write `diff -ruN a b` into the file. The version in `Directory.Build.props` is a part of
  the patch.
