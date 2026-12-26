-- Fails, naming the check and the table, if a stored status is not one of the names; correct those rows by hand and migrate again.
ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_status;
