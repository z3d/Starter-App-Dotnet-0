CREATE UNLOGGED TABLE browser_sessions (
    id varchar(449) COLLATE "C" NOT NULL,
    value bytea NOT NULL,
    expiresattime timestamptz NOT NULL,
    slidingexpirationinseconds bigint NULL,
    absoluteexpiration timestamptz NULL,
    CONSTRAINT pk_browser_sessions PRIMARY KEY (id)
);

CREATE INDEX ix_browser_sessions_expiresattime ON browser_sessions (expiresattime);
