"""Independent client-side wire implementation. No game, private key or user data required."""
import asyncio
import base64
import hashlib
import json
import secrets
import time

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.hazmat.primitives.asymmetric.utils import decode_dss_signature
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDF
import psycopg
import pytest
from websockets.asyncio.client import connect
from websockets.exceptions import ConnectionClosed, InvalidStatus

pytestmark = pytest.mark.asyncio


def sha(text):
    return hashlib.sha256(text.encode()).hexdigest()


def b64(data):
    return base64.urlsafe_b64encode(data).decode().rstrip("=")


def point(key):
    return b64(key.public_key().public_bytes(serialization.Encoding.X962, serialization.PublicFormat.UncompressedPoint))


def new_key():
    return ec.generate_private_key(ec.SECP256R1())


class Device:
    def __init__(self, client):
        self.key, self.exchange = new_key(), new_key()
        self.signing, self.agreement = point(self.key), point(self.exchange)
        self.id = sha(f"PactLock/v2/device\n{self.signing}\n{self.agreement}")
        self.client = client

    def sign(self, message):
        r, s = decode_dss_signature(self.key.sign(message.encode(), ec.ECDSA(hashes.SHA256())))
        return b64(r.to_bytes(32, "big") + s.to_bytes(32, "big"))

    def prepare(self, action, fields, offset=0):
        issued = str(int(time.time()) + offset)
        nonce = b64(secrets.token_bytes(16))
        data = json.dumps(fields, separators=(",", ":"))
        signed = f"PactLock/v2/http\nPOST\n/v2/{action}\n{self.id}\n{issued}\n{nonce}\n{sha(data)}"
        return dict(headers={"X-Pact-Device":self.id, "X-Pact-Time":issued, "X-Pact-Nonce":nonce,
                             "X-Pact-Signature":self.sign(signed), "Content-Type":"application/json"},
                    content=data)

    async def call(self, action, status=200, **fields):
        r = await self.client.post("/v2/" + action, **self.prepare(action, fields))
        assert r.status_code == status, (action, status, r.status_code, r.text)
        return r.json()

    async def register(self):
        assert (await self.call("register", signing=self.signing, agreement=self.agreement))["id"] == self.id
        return self

    async def sync(self, *ack):
        return await self.call("sync", ack=list(ack))

    def proof(self, link):
        return self.sign("\n".join(["PactLock/v2/bind", link["id"], link["owner"], link["guest"],
                                   link["invitation"], self.id]))

    def envelope(self, peer, link, seconds=3600):
        ephemeral = new_key()
        iv = secrets.token_bytes(12)
        msg = dict(link=link, id=secrets.token_hex(16), to=peer.id, ephemeral=point(ephemeral),
                   iv=b64(iv), expires=int(time.time()) + seconds)
        header = "\n".join(["PactLock/v2/seal", link, msg["id"], self.id, peer.id, msg["ephemeral"],
                            msg["iv"], str(msg["expires"])])
        shared = ephemeral.exchange(ec.ECDH(), peer.exchange.public_key())
        key = HKDF(algorithm=hashes.SHA256(), length=32, salt=iv, info=header.encode()).derive(shared)
        msg["box"] = b64(AESGCM(key).encrypt(iv, b'{"type":"request","raw":"test fixture"}', header.encode()))
        msg["signature"] = self.sign(header + "\n" + msg["box"])
        return msg


async def devices(client, n=2):
    return await asyncio.gather(*(Device(client).register() for _ in range(n)))


async def pending(a, b):
    commitment = sha(secrets.token_hex(16))
    await a.call("invite", digest=commitment)
    link = (await b.call("claim", digest=commitment))["link"]
    result = next(x for x in (await a.sync())["links"] if x["id"] == link)
    assert result["guest"] == b.id and result["agreement"] == b.agreement
    return result


async def pair(a, b):
    row = await pending(a, b)
    await asyncio.gather(*(p.call("confirm", link=row["id"], proof=p.proof(row)) for p in (a, b)))
    return row["id"]


async def test_authentication(client):
    d = await Device(client).register()
    await d.register()
    req = d.prepare("sync", {})
    assert (await client.post("/v2/sync", **req)).status_code == 200
    assert (await client.post("/v2/sync", **req)).json()["detail"] == "replayed_request"
    for offset in [-180, 180]:
        assert (await client.post("/v2/sync", **d.prepare("sync", {}, offset))).json()["detail"] == "clock_skew"
    assert (await client.post("/v2/ticket", **d.prepare("sync", {}))).status_code == 401
    req = d.prepare("sync", {})
    req["content"] = '{"ack":[]}'
    assert (await client.post("/v2/sync", **req)).status_code == 401
    req = Device(client).prepare("sync", {})
    req["headers"]["X-Pact-Device"] = d.id
    assert (await client.post("/v2/sync", **req)).status_code == 401
    await Device(client).call("sync", 401)
    await d.call("register", 401, signing=d.signing, agreement=d.signing)


async def test_rejects_unexpected_inputs_without_echo(client):
    d = await Device(client).register()
    response = await d.call("send", 400, raw="Pact1-key|this-must-never-appear")
    assert "Pact1-key" not in json.dumps(response)
    resp = await client.post("/v2/sync", **d.prepare("sync", {"raw":"x"*13000}))
    assert resp.status_code == 413
    req = d.prepare("sync", {})
    req["headers"]["Origin"] = "https://example.org"
    assert (await client.post("/v2/sync", **req)).status_code == 403
    for origin in ("null", "https://pactlock.invalid", "http://127.0.0.1:12345"):
        pre = await client.options("/v2/sync", headers={"Origin":origin,"Access-Control-Request-Method":"POST",
                                   "Access-Control-Request-Headers":"X-Pact-Device,X-Pact-Nonce,X-Pact-Time,X-Pact-Signature"})
        assert pre.headers["access-control-allow-origin"] == origin
    assert (await client.post("/v2/sync?ticket=0", **d.prepare("sync", {}))).status_code == 404


async def test_one_time_claim_cancel_expire(client, postgres):
    a,b,c = await devices(client, 3)
    code = sha(secrets.token_hex(16))
    await a.call("invite", digest=code)
    await a.call("claim", 404, digest=code)
    responses = await asyncio.gather(*(client.post("/v2/claim", **p.prepare("claim", {"digest":code})) for p in (b,c)))
    assert sorted(r.status_code for r in responses) == [200,404]
    await a.call("cancel", digest=code)
    assert (await a.sync())["links"] == []
    link = await pending(a, b)
    await c.call("cancel", digest=link["invitation"])
    assert (await a.sync())["links"][0]["id"] == link["id"]
    await b.call("cancel", digest=link["invitation"])
    assert not (await a.sync())["links"]
    assert not (await b.sync())["links"]
    await a.call("invite", digest=code)
    with psycopg.connect(postgres) as db:
        db.execute("UPDATE invites SET expires=now()-interval '1 minute' WHERE digest=%s", (code,))
    await b.call("claim", 404, digest=code)
    link = await pending(a, b)
    with psycopg.connect(postgres) as db:
        db.execute("UPDATE bindings SET created_at=now()-interval '6 minutes' WHERE id=%s", (link["id"],))
    await b.call("confirm", 404, link=link["id"], proof=b.proof(link))
    assert not (await a.sync())["links"]


async def test_mutual_proof_and_membership(client):
    a,b,c = await devices(client, 3)
    row = await pending(a, b)
    link = row["id"]
    await a.call("confirm", link=link, proof=a.proof(row))
    await b.call("confirm", 401, link=link, proof=a.proof(row))
    await c.call("confirm", 404, link=link, proof=c.proof(row))
    await c.call("unlink", 404, link=link)
    await a.call("send", 403, **a.envelope(b,link))
    assert not (await b.sync())["links"][0]["active"]
    await b.call("confirm", link=link, proof=b.proof(row))
    assert (await a.sync())["links"][0]["active"]
    await a.call("send", 403, **a.envelope(c,link))
    await c.call("send", 404, **c.envelope(a,link))
    await a.call("send", 400, **a.envelope(b,link,-3))
    await a.call("send", 400, **a.envelope(b,link,32*86400))
    tamper = a.envelope(b, link)
    tamper["iv"] = b64(secrets.token_bytes(12))
    await a.call("send", 401, **tamper)
    assert not (await b.sync())["messages"]
    await pair(a,c)
    assert len((await a.sync())["links"]) == 2


async def test_store_forward_ack_and_revocation(client, postgres):
    a,b = await devices(client)
    link = await pair(a,b)
    msg = a.envelope(b,link)
    results = await asyncio.gather(*(a.call("send", **msg) for _ in range(3)))
    assert sorted(x["duplicate"] for x in results) == [False,True,True]
    assert await a.call("pending") == {"ids":[]}
    assert await b.call("pending") == {"ids":[msg["id"]]}
    await a.sync(msg["id"])
    for _ in range(2):
        assert (await b.sync())["messages"] == [{"sender":a.id,"packet":msg}]
    assert not (await b.sync(msg["id"]))["messages"]
    assert await b.call("pending") == {"ids":[]}
    assert (await a.call("send", **msg))["duplicate"] is True
    with psycopg.connect(postgres) as db:
        assert db.execute("SELECT packet,delivered_at IS NOT NULL FROM envelopes WHERE id=%s",
                          (msg["id"],)).fetchone() == (None,True)
    await a.call("send", **a.envelope(b,link))
    await b.call("unlink", link=link)
    assert (await b.sync()) == {"links":[], "messages":[]}
    await a.call("send", 404, **a.envelope(b,link))


async def test_realtime_socket_uses_ticket_once(api,client):
    a,b = await devices(client)
    url = api.replace("http:", "ws:") + "/v2/events"
    token = (await b.call("ticket"))["ticket"]
    with pytest.raises(InvalidStatus):
        async with connect(url, origin="https://example.org", proxy=None):
            pytest.fail("wrong origin")
    async with connect(url, origin="null", proxy=None) as ws:
        await ws.send(token)
        assert json.loads(await ws.recv()) == {"event":"ready"}
        async with connect(url, proxy=None) as duplicate:
            await duplicate.send(token)
            with pytest.raises(ConnectionClosed):
                await duplicate.recv()
        link = await pair(a,b)
        assert json.loads(await asyncio.wait_for(ws.recv(), 2)) == {"event":"sync"}
    msg = a.envelope(b,link)
    await a.call("send", **msg)
    assert (await b.sync())["messages"][0]["packet"] == msg


async def test_rate_limit_is_database_backed(client):
    d = await Device(client).register()
    # Invalid codes still consume attempts. Avoid a minute boundary affecting this test.
    if time.time()%60 > 58:
        await asyncio.sleep(60-time.time()%60+.05)
    for _ in range(10):
        await d.call("claim",404,digest=sha(secrets.token_hex(16)))
    r = await client.post("/v2/claim", **d.prepare("claim", {"digest":sha("unused")}))
    assert r.status_code == 429 and 1 <= int(r.headers["retry-after"]) <= 60


async def test_measurements_and_private_dashboard(client, postgres, api):
    def code():
        value = secrets.token_urlsafe(32)
        with psycopg.connect(postgres) as db:
            db.execute("INSERT INTO admin_access VALUES (%s,'login',now()+interval '1 minute')", (sha(value),))
        return value

    origin = {"Origin": api}
    assert (await client.post("/admin/report", content="7", headers=origin)).status_code == 401
    ticket = code()
    assert (await client.post("/admin/login", content=ticket, headers={"Origin":"https://sloan-yang.com"})).status_code == 403
    login = await client.post("/admin/login", content=ticket, headers=origin)
    assert login.status_code == 200 and "HttpOnly" in login.headers["set-cookie"]
    assert "Secure" in login.headers["set-cookie"] and "SameSite=strict" in login.headers["set-cookie"]
    assert (await client.post("/admin/login", content=ticket, headers=origin)).status_code == 401
    auth = {**origin, "Cookie":"__Host-pact-admin="+login.cookies["__Host-pact-admin"]}

    async def stats():
        response = await client.post("/admin/report", content="30", headers=auth)
        assert response.status_code == 200 and "no-store" in response.headers["cache-control"]
        return response.json()

    before = await stats()
    a, b = await devices(client)
    await a.register()
    link = await pair(a, b)
    await a.call("unlink", link=link)
    await a.sync()
    await b.sync()
    fields = dict(platform="windows", version="0.7.1", lock=secrets.token_hex(16))
    await a.call("usage", 400, **fields, name="not-allowed")
    await a.call("usage", 400, platform="windows", version="untrusted")
    await a.call("usage", **fields)
    await a.call("usage", **fields)
    await b.call("usage", platform="macos", version="0.7.1")
    web = {"Origin":"https://sloan-yang.com","Content-Type":"text/plain"}
    page = dict(event="view", id=secrets.token_hex(16), visitor=secrets.token_hex(16), version="0.7.1")
    send = lambda data, headers=web: client.post("/metrics/site",content=json.dumps(data),headers=headers)
    assert (await send(page, origin)).status_code == 403
    assert (await send({**page, "url":"bad"})).status_code == 400
    assert (await send({**page,"id":secrets.token_hex(16)}, {**web, "DNT":"1"})).status_code == 204
    for e in (page,page,dict(page,event="click",id=secrets.token_hex(16),platform="android"),
              dict(event="qr",id=secrets.token_hex(16),version="0.7.1",platform="android")):
        assert (await send(e)).status_code == 204
    after = await stats()
    for key, n in dict(registered=2,paired=2,pairs=1,active=2,cohort_paired=2,views=1,visitors=1,
                       clickers=1,locks=1,first_locks=1).items():
        assert sum(r[key] for r in after["rows"])-sum(r[key] for r in before["rows"]) == n
    for kind, n in dict(click=1,qr=1,version=2,lock=1).items():
        assert sum(r["hits"] for r in after["items"] if r["kind"] == kind) == n
    for private in [a.id,b.id,fields["lock"],page["visitor"],ticket,link]:
        assert private not in json.dumps(after)
    assert (await client.post("/admin/logout",headers=auth)).status_code == 200
    assert (await client.post("/admin/report",content="7",headers=auth)).status_code == 401


async def test_day_seven_and_repeated_migration(client, postgres):
    from pathlib import Path
    a, b = await devices(client)
    with psycopg.connect(postgres) as db:
        db.execute("UPDATE devices SET created_at=now()-interval '7 days' WHERE id=%s", (a.id,))
        db.execute("UPDATE devices SET created_at=now()-interval '6 days' WHERE id=%s", (b.id,))
    await asyncio.gather(a.sync(), a.sync(), b.sync())
    with psycopg.connect(postgres) as db:
        sql = "SELECT sum(returned),sum(registered),sum(paired) FROM metric_days"
        before = db.execute(sql).fetchone()
        assert before[0] == 1
        db.execute((Path(__file__).parents[1]/"pactlock"/"schema.sql").read_text())
        assert db.execute(sql).fetchone() == before
