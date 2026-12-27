# The database

PostgreSQL 18, one database, three schemas. The model and the migrations are in `shared/src/Dishpatch.Data`.

| Role                 | Password variable                | Used by                | Rights                                                        |
| -------------------- | -------------------------------- | ---------------------- | ------------------------------------------------------------- |
| `dishpatch_owner`    | `DISHPATCH_DB_OWNER_PASSWORD`    | `migrate`, `seed-demo` | owns the schemas and the tables                               |
| `dishpatch_api`      | `DISHPATCH_DB_API_PASSWORD`      | `api`                  | the schema `dishpatch`, table by table                        |
| `dishpatch_kitchen`  | `DISHPATCH_DB_KITCHEN_PASSWORD`  | `kitchen-worker`       | the schema `kitchen`, table by table                          |
| `dishpatch_dispatch` | `DISHPATCH_DB_DISPATCH_PASSWORD` | `dispatch-worker`      | the schema `dispatch`, table by table                         |
| `dishpatch_report`   | `DISHPATCH_DB_REPORT_PASSWORD`   | `sales-report`         | reads some columns of `dishpatch`: no addresses, no customers |

These variables are for `setup.sql`. A running service gets only its own password, as `DISHPATCH_DB_PASSWORD`.

## The order

1. **`setup.sql`**, with `psql`, as an administrator with `CREATEROLE` that owns the database. It need not be a superuser.
   It is safe to run again, and that is how a password is changed.
2. **`migrate`**, with the `api` image.
3. **`seed-demo`**, with the `api` image, only where demo data is wanted.

`local-admin.sql` is only for the local stack and the tests: it makes an administrator like the one on RDS.

## Connection settings

| Variable                     | Default      | Meaning                                                       |
| ---------------------------- | ------------ | ------------------------------------------------------------- |
| `DISHPATCH_DB_HOST`          | required     |                                                               |
| `DISHPATCH_DB_PORT`          | `5432`       |                                                               |
| `DISHPATCH_DB_NAME`          | required     |                                                               |
| `DISHPATCH_DB_PASSWORD`      | required     | the service's own role                                        |
| `DISHPATCH_DB_TLS`           | `VerifyFull` | `VerifyFull`, `Require` (no check of the server) or `Disable` |
| `DISHPATCH_DB_TLS_CA_FILE`   | the system's | a PEM file with the CA certificates to trust                  |
| `DISHPATCH_DB_MAX_POOL_SIZE` | `20`         | connections per process                                       |

`migrate` and `seed-demo` read `DISHPATCH_DB_OWNER_PASSWORD` instead of `DISHPATCH_DB_PASSWORD`.

## A new migration

From `apps/`, after a change of the model:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project shared/src/Dishpatch.Data --startup-project shared/src/Dishpatch.Data
```

A new table needs its `GRANT` in the migration, and a line in `RightsTests`. The old version of the services still runs while
`migrate` changes the database, so a migration must stay compatible with it.
