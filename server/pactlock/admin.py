"""Issue an ephemeral sign-in code locally. Only its digest is stored."""
import os
from pathlib import Path
import secrets

import psycopg

from .protocol import digest


def issue():
    dsn = os.getenv("PACT_DATABASE_URL") or psycopg.conninfo.make_conninfo(
        host=str(Path.cwd() / "run"), dbname="pactlock", user="pactlock_api")
    code = secrets.token_urlsafe(32)
    with psycopg.connect(dsn) as db:
        db.execute("""INSERT INTO admin_access VALUES (%s,'login',now()+interval '2 minutes')""",
                   (digest(code.encode()),))
    return code


if __name__ == "__main__":
    print(issue())
