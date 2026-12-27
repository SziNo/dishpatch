-- The roles and the schemas. An administrator of the server runs it before the first "migrate",
-- and again whenever a password changes: it is safe to run any number of times.
--
--   DISHPATCH_DB_OWNER_PASSWORD=... DISHPATCH_DB_API_PASSWORD=... \
--   DISHPATCH_DB_KITCHEN_PASSWORD=... DISHPATCH_DB_DISPATCH_PASSWORD=... \
--   DISHPATCH_DB_REPORT_PASSWORD=... \
--   psql -h <host> -U <admin> -d <database> -f db/setup.sql
--
-- What the administrator needs: CREATEROLE, and to own the database (the master user on RDS has
-- both). It need not be a superuser. The passwords come from the environment (\getenv), never from
-- the command line, which other users of the machine could see.

\set ON_ERROR_STOP on

\getenv owner_password DISHPATCH_DB_OWNER_PASSWORD
\getenv api_password DISHPATCH_DB_API_PASSWORD
\getenv kitchen_password DISHPATCH_DB_KITCHEN_PASSWORD
\getenv dispatch_password DISHPATCH_DB_DISPATCH_PASSWORD
\getenv report_password DISHPATCH_DB_REPORT_PASSWORD

-- An empty password would create a role that cannot sign in, and say nothing.
\set all_set false
\if :{?owner_password}
\if :{?api_password}
\if :{?kitchen_password}
\if :{?dispatch_password}
\if :{?report_password}
SELECT :'owner_password' <> '' AND :'api_password' <> ''
   AND :'kitchen_password' <> '' AND :'dispatch_password' <> '' AND :'report_password' <> '' AS all_set \gset
\endif
\endif
\endif
\endif
\endif
\if :all_set
\else
DO $$ BEGIN RAISE EXCEPTION 'set all five of DISHPATCH_DB_{OWNER,API,KITCHEN,DISPATCH,REPORT}_PASSWORD'; END $$;
\endif

-- All or nothing.
BEGIN;

-- A new role has no special rights, so NOSUPERUSER and the like are not needed. They are not even
-- allowed: only a superuser may name them.
SELECT format('CREATE ROLE %I LOGIN', name)
FROM unnest(ARRAY['dishpatch_owner', 'dishpatch_api', 'dishpatch_kitchen', 'dishpatch_dispatch', 'dishpatch_report']) AS name
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = name)
\gexec

-- Every run sets the passwords again: this is how one is changed.
ALTER ROLE dishpatch_owner PASSWORD :'owner_password';
ALTER ROLE dishpatch_api PASSWORD :'api_password';
ALTER ROLE dishpatch_kitchen PASSWORD :'kitchen_password';
ALTER ROLE dishpatch_dispatch PASSWORD :'dispatch_password';
ALTER ROLE dishpatch_report PASSWORD :'report_password';

-- Roles that existed before could have more rights than they should. Say so instead of going on.
DO $$
BEGIN
  IF EXISTS (
    SELECT FROM pg_roles
    WHERE rolname IN ('dishpatch_owner', 'dishpatch_api', 'dishpatch_kitchen', 'dishpatch_dispatch', 'dishpatch_report')
      AND (rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls)
  ) THEN
    RAISE EXCEPTION 'a dishpatch role has a server-wide right (superuser, createrole, ...): remove it first';
  END IF;
END $$;

-- Nobody else connects, and nobody uses the public schema.
REVOKE ALL ON DATABASE :"DBNAME" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"DBNAME"
  TO dishpatch_owner, dishpatch_api, dishpatch_kitchen, dishpatch_dispatch, dishpatch_report;
REVOKE ALL ON SCHEMA public FROM PUBLIC;

-- Since PostgreSQL 16 the creator of a role may manage it, but not act as it. Creating a schema
-- for the owner needs that SET right, so take it here and give it back at the end.
GRANT dishpatch_owner TO CURRENT_USER WITH INHERIT FALSE, SET TRUE;

CREATE SCHEMA IF NOT EXISTS dishpatch AUTHORIZATION dishpatch_owner;
CREATE SCHEMA IF NOT EXISTS kitchen AUTHORIZATION dishpatch_owner;
CREATE SCHEMA IF NOT EXISTS dispatch AUTHORIZATION dishpatch_owner;

-- Each service sees its own schema only, and the report the one of the orders. The rights on the tables come from the migrations.
SET LOCAL ROLE dishpatch_owner;
GRANT USAGE ON SCHEMA dishpatch TO dishpatch_api, dishpatch_report;
GRANT USAGE ON SCHEMA kitchen TO dishpatch_kitchen;
GRANT USAGE ON SCHEMA dispatch TO dishpatch_dispatch;
RESET ROLE;

REVOKE dishpatch_owner FROM CURRENT_USER;

COMMIT;
