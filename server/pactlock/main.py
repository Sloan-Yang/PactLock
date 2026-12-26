import asyncio
import contextlib
import ipaddress
import logging
import os
from pathlib import Path
import re
import time

from fastapi import FastAPI, HTTPException, Request, WebSocket, WebSocketDisconnect
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import JSONResponse
import psycopg
from psycopg.rows import dict_row
from psycopg_pool import AsyncConnectionPool, PoolTimeout
from pydantic import ValidationError

from .protocol import digest, validate_headers
from .service import ROUTES, act, authenticate, cleanup, limit, one

ALLOWED = ("https://sloan-yang.com", "https://pactlock.invalid", "null", "file://")
LOOPBACK = r"http://(?:127\.0\.0\.1|localhost)(?::[0-9]{1,5})?"
MAX_BODY = 12288
LOG = logging.getLogger("pactlock")


def allowed(origin):
    return origin is None or origin in ALLOWED or re.fullmatch(LOOPBACK, origin)


def client_ip(request):
    ip = ipaddress.ip_address(request.client.host)
    if ip.is_loopback and os.getenv("PACT_CLOUDFLARED") == "1":
        # Only a local, explicitly configured connector may supply this value.
        with contextlib.suppress(ValueError):
            ip = ipaddress.ip_address(request.headers.get("cf-connecting-ip", ""))
    if ip.version == 6:
        return str(ipaddress.ip_network(f"{ip}/64", strict=False))
    return str(ip)


async def housekeeping(pool):
    while True:
        await asyncio.sleep(60)
        try:
            async with pool.connection() as db:
                await cleanup(db)
        except (psycopg.Error, PoolTimeout):
            LOG.warning("Deferred cleanup while the database is unavailable")


class Wakeups:
    """Events are advisory. Losing one never removes an inbox item."""
    def __init__(self):
        self.clients = {}

    def signal(self, peers):
        for peer in peers:
            for event in self.clients.get(peer, ()):
                event.set()

    async def listen(self, ws, device):
        sockets = self.clients.setdefault(device, set())
        if len(sockets) >= 4:
            await ws.close(4429)
            return
        wake = asyncio.Event()
        sockets.add(wake)
        receive = asyncio.create_task(ws.receive())
        event = None
        try:
            await ws.send_json({"event": "ready"})
            while True:
                event = asyncio.create_task(wake.wait())
                done, _ = await asyncio.wait([receive, event], return_when=asyncio.FIRST_COMPLETED)
                if receive in done:
                    if receive.result()["type"] != "websocket.disconnect":
                        await ws.close(4400)
                    return
                wake.clear()
                await asyncio.wait_for(ws.send_json({"event": "sync"}), timeout=5)
        finally:
            sockets.discard(wake)
            if not sockets:
                self.clients.pop(device, None)
            for task in (receive, event):
                if task:
                    task.cancel()
                    with contextlib.suppress(asyncio.CancelledError, WebSocketDisconnect, RuntimeError):
                        await task


@contextlib.asynccontextmanager
async def lifespan(app):
    dsn = os.environ["PACT_DATABASE_URL"]
    pool = AsyncConnectionPool(dsn, min_size=1, max_size=8, timeout=5, open=False,
                               kwargs={"autocommit": True, "row_factory": dict_row,
                                       "options": "-c statement_timeout=7000 -c lock_timeout=3000"})
    await pool.open(wait=True, timeout=15)
    try:
        async with pool.connection() as db, db.transaction():
            await db.execute(Path(__file__).with_name("schema.sql").read_text())
            await cleanup(db)
        app.state.pool = pool
        app.state.events = Wakeups()
        task = asyncio.create_task(housekeeping(pool))
        try:
            yield
        finally:
            task.cancel()
            with contextlib.suppress(asyncio.CancelledError):
                await task
    finally:
        await pool.close()


app = FastAPI(title="PactLock", version="2", docs_url=None, redoc_url=None, openapi_url=None,
              lifespan=lifespan, redirect_slashes=False)
app.add_middleware(CORSMiddleware, allow_origins=list(ALLOWED), allow_origin_regex=LOOPBACK,
                   allow_methods=["POST", "GET"], allow_credentials=False,
                   allow_headers=["Content-Type", "X-Pact-Device", "X-Pact-Time", "X-Pact-Nonce",
                                  "X-Pact-Signature"], max_age=600)


@app.exception_handler(PoolTimeout)
@app.exception_handler(psycopg.Error)
async def database_error(request, exc):
    if request.scope["type"] == "websocket":
        await request.close(1013)
        return
    if isinstance(exc, psycopg.errors.UniqueViolation):
        return JSONResponse({"detail": "conflict"}, status_code=409)
    LOG.warning("Database operation unavailable (%s)", type(exc).__name__)
    return JSONResponse({"detail": "try_later"}, status_code=503, headers={"Retry-After": "5"})


@app.get("/healthz")
async def health():
    async with app.state.pool.connection() as db:
        await db.execute("SELECT 1 FROM pact_schema WHERE version=1")
    return JSONResponse({"service": "pactlock", "protocol": 2}, headers={"Cache-Control": "no-store"})


@app.post("/v2/{action}")
async def command(action: str, request: Request):
    if action not in ROUTES or request.url.query:
        raise HTTPException(404, "unknown_action")
    if not allowed(request.headers.get("origin")):
        raise HTTPException(403, "invalid_origin")
    if request.headers.get("content-type", "").split(";")[0].strip().lower() != "application/json":
        raise HTTPException(415, "json_required")
    raw = bytearray()
    async for chunk in request.stream():
        if len(chunk) + len(raw) > MAX_BODY:
            raise HTTPException(413, "body_too_large")
        raw.extend(chunk)
    source = client_ip(request)
    async with app.state.pool.connection() as db:
        await limit(db, "ip:" + source, 1200)
        if action in ("register", "claim", "invite"):
            await limit(db, "ip:" + source + ":" + action, 60 if action != "claim" else 30)
        auth = validate_headers(request.headers, int(time.time()))
        try:
            data = ROUTES[action][0].model_validate_json(raw)
        except ValidationError:
            # Do not echo received material, even when a client supplied the wrong file.
            raise HTTPException(400, "invalid_request") from None
        me, key = await authenticate(db, action, auth, bytes(raw), data)
        async with db.transaction():
            body, changed = await act(db, action, me, key, data)
    app.state.events.signal(changed)
    return JSONResponse(body, headers={"Cache-Control": "no-store", "X-Content-Type-Options": "nosniff"})


@app.websocket("/v2/events")
async def events(ws: WebSocket):
    if not allowed(ws.headers.get("origin")) or ws.url.query:
        await ws.close(4403)
        return
    try:
        async with app.state.pool.connection() as db:
            await limit(db, "socket:" + client_ip(ws), 120)
        await ws.accept()
        first = await asyncio.wait_for(ws.receive(), 5)
        token = first.get("text", "")
        if not re.fullmatch("[a-zA-Z0-9_-]{43}", token):
            await ws.close(4401)
            return
        async with app.state.pool.connection() as db:
            device = await one(db, """
                DELETE FROM socket_tickets WHERE digest=%s AND expires>now() RETURNING device
                """, (digest(token.encode()),))
        if not device:
            await ws.close(4401)
            return
        await app.state.events.listen(ws, device["device"])
    except HTTPException:
        await ws.close(4429)
    except asyncio.TimeoutError:
        await ws.close(4408)
    except (WebSocketDisconnect, RuntimeError):
        pass
