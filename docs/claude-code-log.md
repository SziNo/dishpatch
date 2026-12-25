# Claude Code log

A short, honest log of the work: what Claude Code did alone, where it was unsure, what Szino corrected, and what went
wrong.

## Before A0: going through the brief

- **Done alone:** compared the brief's stack with the registries. Found that PrimeVue 5 is no longer MIT, that LocalStack
  is archived and needs a token, and that the Prometheus exporter is still a beta. Found gaps in the brief: no phase had
  the admin and order board APIs, and the OpenAPI drift check came after the frontend needed it.
- **Szino corrected or added:**
  - PrimeVue 4.5.5, which Claude Code proposed, has had no release since April: Szino asked for a look at Vuetify, and it
    was the better choice;
  - the setup SQL's test covers all four roles, two runs and a password change, and runs in CI;
  - a stop after A1's pull request, before auto-merge is turned on.
- **Unsure:** which TypeScript version `vue-tsc` works well with (tried in A7).

## A0: the repository

- **Done alone:** the empty first commit on `main`, the content of `CLAUDE.md`, the README skeleton and these docs, the
  GitHub settings copied from Timeledger.
