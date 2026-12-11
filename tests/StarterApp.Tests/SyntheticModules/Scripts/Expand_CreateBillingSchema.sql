CREATE SCHEMA billing;

CREATE TABLE billing.invoices (
    id uuid NOT NULL,
    tenant_id varchar(100) NOT NULL,
    amount numeric(18, 2) NOT NULL,
    currency varchar(3) NOT NULL,
    date_created timestamptz NOT NULL,
    last_updated timestamptz NOT NULL,
    CONSTRAINT pk_invoices PRIMARY KEY (id)
);

CREATE INDEX ix_invoices_tenant_id ON billing.invoices (tenant_id);

CREATE POLICY tenant_isolation_invoices ON billing.invoices
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), ''))
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), ''));

ALTER TABLE billing.invoices ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY;
