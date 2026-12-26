-- Fails, naming the check and the table, if a stored status is not one of the names; correct those rows, with app.tenant_id set or as a superuser since the owner sees no others, and migrate again.
ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_status;
