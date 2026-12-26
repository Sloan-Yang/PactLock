"""Run one command with a disposable PostgreSQL cluster + loopback API, then clean up."""
import asyncio
import csv
from contextlib import contextmanager
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request

from psycopg.conninfo import make_conninfo

ROOT = Path(__file__).resolve().parents[1]
WIN = sys.platform == "win32"


def binary(name):
    file = name + (".exe" if WIN else "")
    if os.getenv("PACT_PGBIN"):
        return str(Path(os.environ["PACT_PGBIN"]) / file)
    patterns = ("/usr/lib/postgresql/*/bin", "/opt/homebrew/opt/postgresql@*/bin",
                "/usr/local/opt/postgresql@*/bin")
    paths = [Path(os.environ.get("PGBIN", "/nonexistent"))]
    for pattern in patterns:
        paths.extend(sorted(Path("/").glob(pattern[1:]), reverse=True))
    if WIN:
        paths.extend(sorted(Path(os.environ["ProgramFiles"]).glob("PostgreSQL/*/bin"), reverse=True))
    for directory in paths:
        if (directory / file).is_file():
            return str(directory / file)
    if shutil.which(file):
        return shutil.which(file)
    raise RuntimeError("Install PostgreSQL and set PACT_PGBIN to its bin directory")


@contextmanager
def cluster():
    with tempfile.TemporaryDirectory(prefix="pact-ci-", dir=None if WIN else "/tmp") as directory:
        root = Path(directory).resolve()
        db = root / "db"
        init = [binary("initdb"), "-D", str(db), "--no-locale", "--encoding=UTF8", "-U", "pacttest"]
        if WIN:
            # initdb starts PostgreSQL under a restricted token. Inherit only
            # this user's explicit rights, including for the password file.
            who = subprocess.check_output(["whoami", "/user", "/fo", "csv", "/nh"], text=True)
            sid = next(csv.reader(who.splitlines()))[-1]
            subprocess.run(["icacls", str(root), "/grant", "*" + sid + ":(OI)(CI)F"],
                           stdout=subprocess.DEVNULL, check=True)
            with socket.socket() as sock:
                sock.bind(("127.0.0.1", 0))
                port = sock.getsockname()[1]
            password = secrets.token_urlsafe(28)
            password_file = root / "password"
            password_file.write_text(password + "\n", encoding="ascii")
            init.extend(["--auth=scram-sha-256", "--pwfile", str(password_file)])
            config = f"listen_addresses='127.0.0.1'\nport={port}"
            dsn = make_conninfo(host="127.0.0.1", port=port, dbname="postgres", user="pacttest", password=password)
        else:
            init.extend(["--auth-local=trust", "--auth-host=reject"])
            config = f"listen_addresses=''\nunix_socket_directories='{root}'\nunix_socket_permissions=0700"
            dsn = make_conninfo(host=str(root), dbname="postgres", user="pacttest")
        subprocess.run(init, check=True, stdout=subprocess.DEVNULL)
        if WIN:
            password_file.unlink()
        with (db / "postgresql.conf").open("a", encoding="utf8") as conf:
            conf.write(f"\n{config}\njit=off\n")
        ctl = [binary("pg_ctl"), "-D", str(db)]
        subprocess.run(ctl + ["-l", str(root / "postgres.log"), "-w", "start"], check=True)
        try:
            yield dsn
        finally:
            subprocess.run(ctl + ["-m", "fast", "-w", "stop"], check=True)


def run(args):
    if not args:
        raise SystemExit("Specify a test command, e.g. node tests/pairing.cjs")
    with socket.socket() as check:
        if not WIN:
            check.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        check.bind(("127.0.0.1", 18761))
    with cluster() as dsn:
        env = {**os.environ, "PACT_DATABASE_URL": dsn, "PACT_CLOUDFLARED":"0"}
        server = subprocess.Popen([sys.executable, str(Path(__file__).resolve()), "--serve"], cwd=ROOT, env=env)
        try:
            local = urllib.request.build_opener(urllib.request.ProxyHandler({}))
            for _ in range(120):
                if server.poll() is not None:
                    raise RuntimeError("Test server exited")
                try:
                    with local.open("http://127.0.0.1:18761/healthz", timeout=1) as response:
                        if json.load(response).get("protocol") == 2:
                            break
                except OSError:
                    pass
                time.sleep(.2)
            else:
                raise TimeoutError("PactLock test service not ready")
            return subprocess.call(args, env={**os.environ, "PACT_TEST_DSN":dsn})
        finally:
            server.terminate()
            try:
                server.wait(10)
            except subprocess.TimeoutExpired:
                server.kill()
                server.wait()


if __name__ == "__main__":
    if sys.argv[1:] == ["--serve"]:
        import uvicorn
        sys.path.insert(0, str(ROOT))
        config = uvicorn.Config("pactlock.main:app", host="127.0.0.1", port=18761,
                                log_level="warning", access_log=False, proxy_headers=False, ws_max_size=1024)
        if WIN:
            asyncio.set_event_loop_policy(asyncio.WindowsSelectorEventLoopPolicy())
        asyncio.run(uvicorn.Server(config).serve())
    else:
        raise SystemExit(run(sys.argv[1:]))
