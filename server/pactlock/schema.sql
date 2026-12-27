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

-- Calendar-day counters use Asia/Shanghai, independent of the database timezone.
-- Keep deduplication flags on the existing live device, not an activity log.
ALTER TABLE devices ADD COLUMN IF NOT EXISTS synced_on date;
ALTER TABLE devices ADD COLUMN IF NOT EXISTS ever_paired boolean NOT NULL DEFAULT false;
ALTER TABLE devices ADD COLUMN IF NOT EXISTS ever_reported_lock boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS metric_days (
    day date PRIMARY KEY,
    registered bigint NOT NULL DEFAULT 0,
    paired bigint NOT NULL DEFAULT 0,
    pairs bigint NOT NULL DEFAULT 0,
    active bigint NOT NULL DEFAULT 0,
    returned bigint NOT NULL DEFAULT 0,
    cohort_paired bigint NOT NULL DEFAULT 0,
    first_locks bigint NOT NULL DEFAULT 0,
    locks bigint NOT NULL DEFAULT 0,
    views bigint NOT NULL DEFAULT 0,
    visitors bigint NOT NULL DEFAULT 0,
    clickers bigint NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS metric_breakdown (
    day date NOT NULL, kind text NOT NULL, platform text NOT NULL, version text NOT NULL,
    hits bigint NOT NULL DEFAULT 1, PRIMARY KEY(day,kind,platform,version)
);
CREATE TABLE IF NOT EXISTS metric_seen (
    digest text PRIMARY KEY, day date NOT NULL
);
CREATE INDEX IF NOT EXISTS metric_seen_day ON metric_seen(day);
CREATE TABLE IF NOT EXISTS admin_access (
    digest text PRIMARY KEY, kind text NOT NULL CHECK(kind IN ('login','session')), expires timestamptz NOT NULL
);
-- Only the first installation imports surviving identities and confirmed bindings.
DO $$
BEGIN
    INSERT INTO pact_schema(version) VALUES (2) ON CONFLICT DO NOTHING;
    IF FOUND THEN
        INSERT INTO metric_days(day,registered)
          SELECT (created_at AT TIME ZONE 'Asia/Shanghai')::date,count(*) FROM devices GROUP BY 1;
        INSERT INTO metric_days(day,pairs)
          SELECT (active_at AT TIME ZONE 'Asia/Shanghai')::date,count(*) FROM bindings
          WHERE active_at IS NOT NULL GROUP BY 1
          ON CONFLICT(day) DO UPDATE SET pairs=excluded.pairs;
        WITH first_pair AS (
          SELECT id,min((active_at AT TIME ZONE 'Asia/Shanghai')::date) AS day FROM
          (SELECT owner AS id,active_at FROM bindings UNION ALL SELECT guest,active_at FROM bindings) AS b
          WHERE active_at IS NOT NULL GROUP BY id
        ), marked AS (
          UPDATE devices d SET ever_paired=true FROM first_pair f WHERE d.id=f.id RETURNING f.day
        )
        INSERT INTO metric_days(day,paired) SELECT day,count(*) FROM marked GROUP BY day
          ON CONFLICT(day) DO UPDATE SET paired=excluded.paired;
        INSERT INTO metric_days(day,cohort_paired)
          SELECT (created_at AT TIME ZONE 'Asia/Shanghai')::date,count(*) FROM devices WHERE ever_paired GROUP BY 1
          ON CONFLICT(day) DO UPDATE SET cohort_paired=excluded.cohort_paired;
    END IF;
END $$;
