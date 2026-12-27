"""Transactional mailbox. The service never decides whether an app can run."""
import secrets
import time

from fastapi import HTTPException
from psycopg.types.json import Jsonb

from . import metrics
from .protocol import (
    Binding, Confirm, Envelope, Invitation, Model, Register, Sync, check_point,
    confirmation, decode, device_id, digest, envelope_text, http_text, verify,
)

# Maximum successful or failed attempts per minute and device, after signature checks.
ROUTES = {
    "register": (Register, 12),
    "invite": (Invitation, 12),
    "cancel": (Invitation, 18),
    "claim": (Invitation, 10),
    "confirm": (Confirm, 30),
    "unlink": (Binding, 20),
    "sync": (Sync, 120),
    "usage": (metrics.Usage, 12),
    "send": (Envelope, 60),
    "ticket": (Model, 20),
    "pending": (Model, 120),
}


async def one(db, query, args=()):
    return await (await db.execute(query, args)).fetchone()


async def many(db, query, args=()):
    return await (await db.execute(query, args)).fetchall()


async def limit(db, bucket: str, maximum: int):
    # One atomic UPSERT per fixed window. No raw IPs in the rate-limit table.
    row = await one(db, """
        INSERT INTO rate_windows (bucket, epoch, hits) VALUES (%s, %s, 1)
        ON CONFLICT (bucket) DO UPDATE SET
          hits=CASE WHEN rate_windows.epoch=EXCLUDED.epoch THEN rate_windows.hits+1 ELSE 1 END,
          epoch=EXCLUDED.epoch RETURNING hits
        """, (digest(bucket.encode()), int(time.time()) // 60))
    if row["hits"] > maximum:
        raise HTTPException(429, "rate_limited", headers={"Retry-After": str(60 - int(time.time()) % 60)})


async def authenticate(db, action, headers, body, model):
    me, issued, nonce, proof = headers
    if action == "register":
        if (device_id(model.signing, model.agreement) != me or model.signing == model.agreement):
            raise HTTPException(401, "invalid_identity")
        check_point(model.agreement)
        key = model.signing
    else:
        device = await one(db, "SELECT signing FROM devices WHERE id=%s", (me,))
        if not device:
            raise HTTPException(401, "not_registered")
        key = device["signing"]
    verify(key, http_text("/v2/" + action, me, issued, nonce, body), proof)
    await limit(db, action + ":" + me, ROUTES[action][1])
    # Persist replay protection even if the subsequent action fails or rolls back.
    async with db.transaction():
        if action == "register":
            created = await db.execute("""
                INSERT INTO devices (id, signing, agreement) VALUES (%s, %s, %s)
                ON CONFLICT (id) DO NOTHING
                """, (me, model.signing, model.agreement))
            if created.rowcount:
                await metrics.observe(db, "registered", me)
        inserted = await db.execute("""
            INSERT INTO nonces(device, nonce) VALUES (%s,%s) ON CONFLICT DO NOTHING
            """, (me, nonce))
        if not inserted.rowcount:
            raise HTTPException(409, "replayed_request")
    return me, key


async def require_link(db, me, link_id):
    row = await one(db, """
        SELECT * FROM bindings WHERE id=%s AND (owner=%s OR guest=%s)
          AND (active_at IS NOT NULL OR created_at > now()-interval '5 minutes')
        FOR UPDATE
        """, (link_id, me, me))
    if row is None:
        raise HTTPException(404, "link_unavailable")
    return row, row["guest"] if row["owner"] == me else row["owner"]


async def claim(db, me, invitation):
    row = await one(db, """
        SELECT owner FROM invites WHERE digest=%s AND expires>now() FOR UPDATE
        """, (invitation,))
    if not row or row["owner"] == me:
        raise HTTPException(404, "invite_unavailable")
    owner = row["owner"]
    # Serialize claims involving either participant to enforce the binding cap.
    await db.execute("SELECT id FROM devices WHERE id IN (%s,%s) ORDER BY id FOR NO KEY UPDATE", (owner, me))
    await db.execute("""
        DELETE FROM bindings WHERE active_at IS NULL AND created_at <= now()-interval '5 minutes'
        AND (owner IN (%s,%s) OR guest IN (%s,%s))
        """, (owner, me, owner, me))
    for participant in (owner, me):
        count = await one(db, "SELECT count(*) AS n FROM bindings WHERE owner=%s OR guest=%s",
                          (participant, participant))
        if count["n"] >= 32:
            raise HTTPException(409, "device_limit")
    link = secrets.token_hex(16)
    created = await db.execute("""
        INSERT INTO bindings (id, owner, guest, invitation) VALUES (%s,%s,%s,%s)
        ON CONFLICT DO NOTHING
        """, (link, owner, me, invitation))
    if not created.rowcount:
        raise HTTPException(409, "already_linked")
    await db.execute("DELETE FROM invites WHERE digest=%s", (invitation,))
    return {"link": link}, [owner, me]


async def sync(db, me, data):
    if data.ack:
        await db.execute("""
            UPDATE envelopes SET packet=NULL, delivered_at=now()
            WHERE id=ANY(%s) AND recipient=%s AND delivered_at IS NULL
            """, (data.ack, me))
    links = await many(db, """
        SELECT b.id, b.owner, b.guest, b.invitation, b.owner_proof, b.guest_proof,
               d.signing, d.agreement, b.active_at IS NOT NULL AS active,
               floor(extract(epoch FROM b.created_at))::bigint+300 AS deadline
        FROM bindings b JOIN devices d ON d.id=CASE WHEN b.owner=%s THEN b.guest ELSE b.owner END
        WHERE (b.owner=%s OR b.guest=%s)
          AND (b.active_at IS NOT NULL OR b.created_at>now()-interval '5 minutes')
        ORDER BY b.created_at, b.id
        """, (me, me, me))
    messages = await many(db, """
        SELECT sender, packet FROM envelopes
        WHERE recipient=%s AND delivered_at IS NULL AND expires>now() AND binding=ANY(%s)
        ORDER BY created_at, id LIMIT 32
        """, (me, [row["id"] for row in links if row["active"]]))
    return {"links": links, "messages": messages}, []


async def send(db, me, key, data):
    row, peer = await require_link(db, me, data.link)
    if peer != data.to or row["active_at"] is None:
        raise HTTPException(403, "binding_required")
    now = int(time.time())
    if not now < data.expires <= now + 30 * 86400 + 120:
        raise HTTPException(400, "invalid_expiry")
    check_point(data.ephemeral)
    decode(data.iv, 12)
    decode(data.box)
    text = envelope_text(data, me)
    verify(key, text, data.signature)
    fingerprint = digest(text)
    # The same signed envelope may be submitted again after a lost HTTP response.
    # The pending count must be checked after acquiring the recipient lock.
    await db.execute("SELECT pg_advisory_xact_lock(hashtextextended(%s,42))", (peer,))
    old = await one(db, "SELECT digest FROM envelopes WHERE id=%s", (data.id,))
    if old:
        if old["digest"] != fingerprint:
            raise HTTPException(409, "message_conflict")
        return {"id": data.id, "duplicate": True}, []
    waiting = await one(db, """
        SELECT count(*) AS n FROM envelopes
        WHERE recipient=%s AND delivered_at IS NULL AND expires>now()
        """, (peer,))
    if waiting["n"] >= 512:
        raise HTTPException(409, "mailbox_full")
    await db.execute("""
        INSERT INTO envelopes(id,binding,sender,recipient,digest,packet,expires)
        VALUES (%s,%s,%s,%s,%s,%s,to_timestamp(%s))
        """, (data.id, data.link, me, peer, fingerprint, Jsonb(data.model_dump()), data.expires))
    return {"id": data.id, "duplicate": False}, [peer]


async def act(db, action, me, key, data):
    """Return response plus device IDs to wake *after* commit."""
    if action == "register":
        return {"id": me}, []
    if action == "invite":
        row = await one(db, """
            INSERT INTO invites(owner,digest) VALUES (%s,%s)
            ON CONFLICT(owner) DO UPDATE SET digest=EXCLUDED.digest,expires=EXCLUDED.expires
            RETURNING floor(extract(epoch FROM expires))::bigint AS expires
            """, (me, data.digest))
        return row, []
    if action == "cancel":
        await db.execute("DELETE FROM invites WHERE owner=%s AND digest=%s", (me, data.digest))
        # A guest can also cancel after a lost claim response, before it knows
        # the binding ID. Neither participant may cancel an active binding here.
        old = await one(db, """
            DELETE FROM bindings WHERE (owner=%s OR guest=%s) AND invitation=%s
            AND active_at IS NULL RETURNING owner,guest
            """, (me, me, data.digest))
        return {"ok": True}, [old["owner"], old["guest"]] if old else []
    if action == "claim":
        return await claim(db, me, data.digest)
    if action in ("confirm", "unlink"):
        link, peer = await require_link(db, me, data.link)
        if action == "unlink":
            await db.execute("DELETE FROM bindings WHERE id=%s", (link["id"],))
            return {"ok": True}, [me, peer]
        verify(key, confirmation(link, me), data.proof)
        mine = "owner_proof" if link["owner"] == me else "guest_proof"
        if not link[mine]:
            link[mine] = data.proof
            await db.execute("""
                UPDATE bindings SET owner_proof=%s, guest_proof=%s,
                  active_at=CASE WHEN %s THEN now() END WHERE id=%s
                """, (link["owner_proof"], link["guest_proof"],
                      bool(link["owner_proof"] and link["guest_proof"]), link["id"]))
            if link["owner_proof"] and link["guest_proof"]:
                await metrics.observe(db, "paired", me, peer)
        return {"ok": True}, [me, peer]
    if action == "send":
        return await send(db, me, key, data)
    if action == "sync":
        result = await sync(db, me, data)
        await metrics.observe(db, "sync", me)
        return result
    if action == "usage":
        await metrics.usage(db, me, data)
        return {"ok": True}, []
    if action == "pending":
        # The foreground desktop can notify while its web view is closed.
        # No ciphertext or custody metadata is returned and nothing is acknowledged.
        rows = await many(db, """
            SELECT id FROM envelopes
            WHERE recipient=%s AND delivered_at IS NULL AND expires>now()
            ORDER BY created_at,id LIMIT 64
            """, (me,))
        return {"ids": [row["id"] for row in rows]}, []
    if action == "ticket":
        token = secrets.token_urlsafe(32)
        await db.execute("INSERT INTO socket_tickets (digest,device) VALUES (%s,%s)",
                         (digest(token.encode()), me))
        return {"ticket": token}, []
    raise HTTPException(404, "unknown_action")


async def cleanup(db):
    for stmt in (
        "DELETE FROM metric_seen WHERE day < (now() AT TIME ZONE 'Asia/Shanghai')::date",
        "DELETE FROM admin_access WHERE expires<=now()",
        "DELETE FROM nonces WHERE expires<=now()",
        "DELETE FROM invites WHERE expires<=now()",
        "DELETE FROM socket_tickets WHERE expires<=now()",
        "DELETE FROM rate_windows WHERE epoch < floor(extract(epoch FROM now())/60)-2",
        "DELETE FROM bindings WHERE active_at IS NULL AND created_at<=now()-interval '5 minutes'",
        "DELETE FROM envelopes WHERE expires<=now()",
        """DELETE FROM devices d WHERE d.created_at < now()-interval '30 days'
            AND NOT EXISTS (SELECT 1 FROM bindings WHERE owner=d.id OR guest=d.id)
            AND NOT EXISTS (SELECT 1 FROM invites WHERE owner=d.id)
            AND NOT EXISTS (SELECT 1 FROM nonces WHERE device=d.id)""",
    ):
        await db.execute(stmt)
