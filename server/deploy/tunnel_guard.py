"""Supervise PactLock's two HTTP/2 connectors in a single user systemd unit.

An upstream TCP mapping can disappear while cloudflared and its /ready endpoint
still look healthy. Only act on repeated evidence from our own child sockets.
The token is read by cloudflared itself, never by this supervisor.
"""
from dataclasses import dataclass, field
import os
from pathlib import Path
import signal
import subprocess
import sys
import time


def stalled_edges(proc: Path) -> frozenset[str]:
    """Return the socket IDs only when every established edge is retransmitting."""
    owned = set()
    for fd in (proc / "fd").iterdir():
        try:
            link = os.readlink(fd)
        except FileNotFoundError:  # descriptor closed during sampling
            continue
        if link.startswith("socket:[") and link.endswith("]"):
            owned.add(link[8:-1])

    stalled = set()
    for filename in ("tcp", "tcp6"):
        table = proc / "net" / filename
        if filename == "tcp6" and not table.exists():
            continue
        # These tables cover the network namespace. Discard unrelated rows
        # before reading queue or retransmission fields. No addresses are logged.
        with table.open() as stream:
            for row in stream:
                fields = row.split()
                if len(fields) < 10 or fields[9] not in owned:
                    continue
                if fields[3] != "01" or not fields[2].endswith(":1EA4"):  # ESTABLISHED, 7844
                    continue
                queued = int(fields[4].split(":")[0], 16)
                timeouts = int(fields[6], 16)  # unrecovered retransmission timeouts
                if not queued or timeouts < 3:
                    return frozenset()
                stalled.add(fields[9])
    return frozenset(stalled)


@dataclass
class Replica:
    name: str
    start_after: float = 0
    child: subprocess.Popen | None = None
    previous: frozenset[str] = field(default_factory=frozenset)
    warned: bool = False

    def start(self, command, now):
        self.child = subprocess.Popen(command)
        self.previous = frozenset()
        self.start_after = now + 20  # bound retries even if a route stays down
        print(f"Started PactLock connector {self.name}", flush=True)

    def tick(self, command, now):
        if self.child is None:
            if now >= self.start_after:
                self.start(command, now)
            return
        if self.child.poll() is not None:
            print(f"Connector {self.name} exited ({self.child.returncode})", flush=True)
            self.child = None
            return
        try:
            current = stalled_edges(Path("/proc") / str(self.child.pid))
        except (OSError, ValueError):
            # No visibility is not a reason to disconnect users.
            if not self.warned:
                print(f"TCP sampling unavailable for connector {self.name}", flush=True)
                self.warned = True
            self.previous = frozenset()
            return
        if current and current == self.previous and now >= self.start_after:
            print(f"Reconnecting {self.name}: all {len(current)} edge sockets stalled", flush=True)
            # All of this replica's connections have already failed. Do not
            # wait through the normal drain period while another serves users.
            self.child.terminate()
            try:
                self.child.wait(timeout=1)
            except subprocess.TimeoutExpired:
                self.child.kill()
                self.child.wait()
            self.child = None
            self.start(command, time.monotonic())
            return
        self.previous = current


def run(command):
    stopping = False

    def stop(*_):
        nonlocal stopping
        stopping = True

    signal.signal(signal.SIGTERM, stop)
    signal.signal(signal.SIGINT, stop)
    replicas = (Replica("A"), Replica("B", time.monotonic() + 5))
    try:
        while not stopping:
            for replica in replicas:
                if not stopping:
                    replica.tick(command, time.monotonic())
            if not stopping:
                time.sleep(2)
    finally:
        for replica in replicas:
            if replica.child is not None:
                replica.child.terminate()
        for replica in replicas:
            if replica.child is not None:
                replica.child.wait()  # systemd bounds the normal shutdown interval


if __name__ == "__main__":
    run(sys.argv[1:])
