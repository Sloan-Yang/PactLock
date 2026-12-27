"""Daily totals. Never store a report body or link web visits with relay identities."""
from datetime import datetime, timedelta, timezone
import logging
from typing import Annotated, Literal

import psycopg
from pydantic import Field

from .protocol import Identifier, Model, digest

ZONE = timezone(timedelta(hours=8))
Version = Annotated[str, Field(pattern=r"^[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}$")]
Platform = Literal["windows", "macos", "android"]


class Usage(Model):
    platform: Platform
    version: Version
    lock: Identifier | None = None


class Visit(Model):
    event: Literal["view", "click", "link", "qr"]
    id: Identifier
    visitor: Identifier | None = None
    platform: Platform | None = None
    version: Version


def today():
    return datetime.now(ZONE).date()


async def count(db, day, field):
    assert field in {"registered", "paired", "pairs", "active", "returned", "cohort_paired",
                     "first_locks", "locks", "views", "visitors", "clickers"}
    await db.execute(f"""INSERT INTO metric_days(day,{field}) VALUES (%s,1)
        ON CONFLICT(day) DO UPDATE SET {field}=metric_days.{field}+1""", (day,))


async def once(db, day, key):
    h = digest(f"metrics/{day}/{key}".encode())
    row = await db.execute("INSERT INTO metric_seen VALUES (%s,%s) ON CONFLICT DO NOTHING", (h, day))
    return row.rowcount == 1


async def breakdown(db, day, kind, event):
    await db.execute("""INSERT INTO metric_breakdown(day,kind,platform,version) VALUES (%s,%s,%s,%s)
        ON CONFLICT(day,kind,platform,version) DO UPDATE SET hits=metric_breakdown.hits+1""",
                     (day, kind, event.platform, event.version))


async def visit(db, event):
    day = today()
    if not await once(db, day, "event/" + event.id):
        return
    if event.visitor and await once(db, day, "visit/" + event.visitor):
        await count(db, day, "visitors")
    if event.event == "view":
        await count(db, day, "views")
    else:
        if event.visitor and await once(db, day, "download/" + event.visitor):
            await count(db, day, "clickers")
        await breakdown(db, day, event.event, event)


async def usage(db, device, event):
    day = today()
    if event.lock:
        if not await once(db, day, "lock/" + device + event.lock):
            return
        row = await db.execute("""UPDATE devices SET ever_reported_lock=true
            WHERE id=%s AND NOT ever_reported_lock""", (device,))
        if row.rowcount:
            await count(db, day, "first_locks")
        await count(db, day, "locks")
        await breakdown(db, day, "lock", event)
    if await once(db, day, "version/" + device):
        await breakdown(db, day, "version", event)


async def observe(db, kind, device, peer=None):
    # Isolate counters from the enclosing registration, sync or pairing transaction.
    try:
        async with db.transaction():
            if kind == "registered":
                row = await (await db.execute("""SELECT (created_at AT TIME ZONE 'Asia/Shanghai')::date AS day
                    FROM devices WHERE id=%s""", (device,))).fetchone()
                await count(db, row["day"], "registered")
                return
            day = today()
            if kind == "sync":
                row = await (await db.execute("""UPDATE devices SET synced_on=%s WHERE id=%s AND
                    (synced_on IS NULL OR synced_on<%s)
                    RETURNING (created_at AT TIME ZONE 'Asia/Shanghai')::date AS cohort""",
                                              (day, device, day))).fetchone()
                if row:
                    if day == row["cohort"] + timedelta(days=7):
                        await count(db, row["cohort"], "returned")
                    await count(db, day, "active")
            elif kind == "paired":
                for who in sorted((device, peer)):
                    row = await (await db.execute("""UPDATE devices SET ever_paired=true
                        WHERE id=%s AND NOT ever_paired
                        RETURNING (created_at AT TIME ZONE 'Asia/Shanghai')::date AS cohort""", (who,))).fetchone()
                    if row:
                        await count(db, row["cohort"], "cohort_paired")
                        await count(db, day, "paired")
                await count(db, day, "pairs")
    except psycopg.Error:
        logging.getLogger("pactlock").warning("Skipped a daily counter")


async def report(db, days):
    now = datetime.now(ZONE)
    last = now.date()
    start = last - timedelta(days=days - 1)
    first = await (await db.execute("""SELECT (installed_at AT TIME ZONE 'Asia/Shanghai')::date AS day
        FROM pact_schema WHERE version=2""")).fetchone()
    rows = await (await db.execute("SELECT * FROM metric_days WHERE day BETWEEN %s AND %s ORDER BY day",
                                   (start, last))).fetchall()
    items = await (await db.execute("""SELECT day,kind,platform,version,hits FROM metric_breakdown
        WHERE day BETWEEN %s AND %s ORDER BY day,kind,hits DESC LIMIT 10000""", (start,last))).fetchall()
    # Include only cohorts with a complete seventh day of observable syncs.
    eligible = [r for r in rows if first["day"] <= r["day"] < last - timedelta(days=7)]
    return dict(updated=now, since=first["day"], start=start, today=last, rows=rows, items=items,
                eligible=sum(r["registered"] for r in eligible), retained=sum(r["returned"] for r in eligible))
