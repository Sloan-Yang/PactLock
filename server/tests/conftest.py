"""Run the actual ASGI service on a loopback socket and a disposable database."""
import os
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import time

import httpx
import psycopg
from psycopg import sql
from psycopg.conninfo import make_conninfo
import pytest
import pytest_asyncio


@pytest.fixture(scope="session")
def postgres():
    admin = os.getenv("PACT_TEST_DSN")
    if not admin:
        pytest.fail("Supply PACT_TEST_DSN for a development database user with CREATEDB")
    name = "pact_test_" + secrets.token_hex(8)
    with psycopg.connect(admin, autocommit=True) as db:
        db.execute(sql.SQL("CREATE DATABASE {}").format(sql.Identifier(name)))
        try:
            yield make_conninfo(admin, dbname=name)
        finally:
            db.execute(sql.SQL("DROP DATABASE {} WITH (FORCE)").format(sql.Identifier(name)))


@pytest.fixture(scope="session")
def api(postgres):
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        url = f"http://127.0.0.1:{listener.getsockname()[1]}"
        with subprocess.Popen(
            [sys.executable, "-m", "uvicorn", "pactlock.main:app", "--fd", str(listener.fileno()),
             "--no-proxy-headers", "--no-access-log", "--ws-max-size", "1024"],
            cwd=Path(__file__).resolve().parents[1],
            pass_fds=(listener.fileno(),),
            env={**os.environ, "PACT_DATABASE_URL": postgres, "PACT_CLOUDFLARED": "0"}
        ) as proc:
            try:
                with httpx.Client(base_url=url, trust_env=False, timeout=1) as client:
                    for _ in range(80):
                        if proc.poll() is not None:
                            pytest.fail("Test API exited on startup")
                        try:
                            if client.get("/healthz").json() == {"service":"pactlock", "protocol":2}:
                                break
                        except httpx.HTTPError:
                            pass
                        time.sleep(.1)
                    else:
                        pytest.fail("Test API failed health check")
                yield url
            finally:
                proc.terminate()
                try:
                    proc.wait(10)
                except subprocess.TimeoutExpired:
                    proc.kill()


@pytest_asyncio.fixture
async def client(api):
    async with httpx.AsyncClient(base_url=api, trust_env=False, timeout=5) as c:
        yield c
