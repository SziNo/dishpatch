-- The past of a shop that has been open for two months: delivered orders with one to three dishes each. A slow query is
-- often slow only with real amounts of data, and a stack that has just started has none.
--
--   psql --set orders=40000 --file old-orders.sql        (on a copy of the demo data only)
\set ON_ERROR_STOP on
BEGIN;

INSERT INTO dishpatch.users (id, subject, display_name, created_at)
SELECT gen_random_uuid(), 'former-customer-' || number, 'Former Customer ' || number, now() - interval '61 days'
FROM generate_series(1, 200) AS number;

CREATE TEMPORARY TABLE past ON COMMIT DROP AS
SELECT gen_random_uuid() AS id,
       1 + number % 200 AS customer,
       1 + number % (SELECT count(*) FROM dishpatch.restaurants) AS restaurant,
       now() - interval '1 day' - number * interval '60 days' / :orders AS created_at
FROM generate_series(1, :orders) AS number;

CREATE TEMPORARY TABLE lines ON COMMIT DROP AS
SELECT past.id, dish.id AS dish_id, dish.name, dish.price_cents, 1 + dish.place % 2 AS quantity
FROM past
JOIN (SELECT id, row_number() OVER (ORDER BY name, id) AS place FROM dishpatch.restaurants) AS restaurant ON restaurant.place = past.restaurant
CROSS JOIN LATERAL (
    SELECT d.id, d.name, d.price_cents, row_number() OVER (ORDER BY md5(d.id::text || past.id::text)) AS place
    FROM dishpatch.dishes AS d JOIN dishpatch.menu_categories AS c ON c.id = d.category_id
    WHERE c.restaurant_id = restaurant.id
) AS dish
WHERE dish.place <= 1 + past.customer % 3;
CREATE INDEX ON lines (id);
ANALYZE lines;

INSERT INTO dishpatch.orders (id, customer_id, restaurant_id, status, total_cents, delivery_address, created_at, updated_at, checkout_id)
SELECT past.id, customer.id, restaurant.id, 'delivered', (SELECT sum(price_cents * quantity) FROM lines WHERE lines.id = past.id),
       'Example Street 1', past.created_at, past.created_at + interval '40 minutes', gen_random_uuid()
FROM past
JOIN (SELECT id, row_number() OVER (ORDER BY id) AS place FROM dishpatch.users WHERE subject LIKE 'former-customer-%') AS customer ON customer.place = past.customer
JOIN (SELECT id, row_number() OVER (ORDER BY name, id) AS place FROM dishpatch.restaurants) AS restaurant ON restaurant.place = past.restaurant;

INSERT INTO dishpatch.order_lines (order_id, dish_id, dish_name, unit_price_cents, quantity)
SELECT id, dish_id, name, price_cents, quantity FROM lines;

COMMIT;
ANALYZE dishpatch.orders, dishpatch.order_lines, dishpatch.users;
