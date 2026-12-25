-- LOCAL AND TESTS ONLY. Makes an administrator like the master user of RDS: it can create roles
-- and owns the database, but is not a superuser. The container's superuser runs this once; after
-- that everything uses this administrator, so a script that needs more fails here and not on RDS.
\set ON_ERROR_STOP on
CREATE ROLE dishpatch_admin LOGIN CREATEROLE PASSWORD 'admin-local-only';
CREATE DATABASE dishpatch OWNER dishpatch_admin;
