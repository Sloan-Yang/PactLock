-- One database per installation. Migrations are applied under a transaction lock.
SELECT pg_advisory_xact_lock(980752, 2);
CREATE TABLE IF NOT EXISTS pact_schema (
    version integer PRIMARY KEY, installed_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS devices (
    id text PRIMARY KEY CHECK (id ~ '^[0-9a-f]{64}$'),
    signing text NOT NULL UNIQUE CHECK (length(signing) = 87),
    agreement text NOT NULL UNIQUE CHECK (length(agreement) = 87),
    created_at timestamptz NOT NULL DEFAULT now(),
    CHECK (agreement <> signing)
);
CREATE TABLE IF NOT EXISTS nonces (
    device text NOT NULL REFERENCES devices ON DELETE CASCADE,
    nonce text NOT NULL CHECK (length(nonce)=22),
    expires timestamptz NOT NULL DEFAULT now() + interval '6 minutes',
    PRIMARY KEY (device, nonce)
);
CREATE INDEX IF NOT EXISTS nonces_expiry ON nonces (expires);
CREATE TABLE IF NOT EXISTS invites (
    owner text PRIMARY KEY REFERENCES devices,
    digest text NOT NULL UNIQUE CHECK (length(digest)=64),
    expires timestamptz NOT NULL DEFAULT now() + interval '5 minutes'
);
CREATE TABLE IF NOT EXISTS bindings (
    id text PRIMARY KEY CHECK (id ~ '^[0-9a-f]{32}$'),
    owner text NOT NULL REFERENCES devices,
    guest text NOT NULL REFERENCES devices,
    -- Retain the commitment, not the human-readable code.
    invitation text NOT NULL UNIQUE CHECK (length(invitation)=64),
    owner_proof text CHECK (length(owner_proof)=86),
    guest_proof text CHECK (length(guest_proof)=86),
    created_at timestamptz NOT NULL DEFAULT now(),
    active_at timestamptz,
    CHECK (owner <> guest),
    CHECK ((owner_proof IS NOT NULL AND guest_proof IS NOT NULL)=(active_at IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS bindings_pair ON bindings (least(owner, guest), greatest(owner, guest));
CREATE INDEX IF NOT EXISTS bindings_owner ON bindings (owner);
CREATE INDEX IF NOT EXISTS bindings_guest ON bindings (guest);
CREATE TABLE IF NOT EXISTS envelopes (
    id text PRIMARY KEY CHECK (id ~ '^[0-9a-f]{32}$'),
    binding text NOT NULL REFERENCES bindings ON DELETE CASCADE,
    sender text NOT NULL REFERENCES devices,
    recipient text NOT NULL REFERENCES devices,
    digest text NOT NULL CHECK (length(digest)=64),
    -- Authenticated opaque packet. Ack erases the payload but retains a replay tombstone.
    packet jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    expires timestamptz NOT NULL,
    delivered_at timestamptz,
    CHECK ((packet IS NULL)=(delivered_at IS NOT NULL)),
    CHECK (sender <> recipient)
);
CREATE INDEX IF NOT EXISTS envelopes_queue ON envelopes (recipient, created_at, id) WHERE delivered_at IS NULL;
CREATE INDEX IF NOT EXISTS envelopes_expiry ON envelopes (expires);
CREATE TABLE IF NOT EXISTS socket_tickets (
    digest text PRIMARY KEY,
    device text NOT NULL REFERENCES devices,
    expires timestamptz NOT NULL DEFAULT now() + interval '30 seconds'
);
CREATE INDEX IF NOT EXISTS socket_expiry ON socket_tickets (expires);
CREATE TABLE IF NOT EXISTS rate_windows (
    bucket text PRIMARY KEY,
    epoch bigint NOT NULL, hits integer NOT NULL
);
INSERT INTO pact_schema(version) VALUES (1) ON CONFLICT DO NOTHING;
