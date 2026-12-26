# Scenarios only for the platform

Three failures that need Kubernetes, or a real secret store. They cannot be a part of the [dataset](../../../dataset/README.md): the local stack has no nodes, no evictions and no secrets that change.
Each file says how to start it, what should be seen, and the right answer. `truth.json` has the answers for a program, in the words of a [diagnosis](../../../dataset/diagnosis.schema.json).

| Scenario                                        | Level  | Started by                                            | What people notice                             | Tried so far                             |
| ----------------------------------------------- | ------ | ----------------------------------------------------- | ---------------------------------------------- | ---------------------------------------- |
| [rotated-password](rotated-password.md)         | hard   | a new password for `dishpatch_api`, without a restart | nothing at first, then some requests fail      | the same change on the local stack, once |
| [lost-node](lost-node.md)                       | medium | a node is switched off                                | some errors for about a minute                 | **no**                                   |
| [evicted-for-its-logs](evicted-for-its-logs.md) | hard   | a deploy with a small storage limit                   | almost nothing: now and then a pod is replaced | only how much the API logs               |

- **What was not measured is an expectation.** Run each one on the platform first, compare, and repair the file and `truth.json`. Only then may an AI be scored with it.
- They belong to neither `dev` nor `holdout` yet. Decide it before the first run with an AI, and write it into `dataset/scenarios.json` when a runner for the platform exists.
- The service `platform` in a diagnosis means: below the services, so a node or the cluster itself.
- The AI under test must not read this folder, as all of `docs/incidents/`.
