"""Opt-in Linux network test. Run from the repository root as a regular user.

Creates an unprivileged, loopback-only network namespace and exercises the real
guard against disposable clients. Never starts cloudflared or accesses a token.
"""
import json
import os
from pathlib import Path
import socket
import socketserver
import subprocess
import sys
import tempfile
import threading
import time

HERE = Path(__file__).resolve()
GUARD = Path("server/deploy/tunnel_guard.py").resolve()
LOCAL = ("127.0.0.1", 7844)


def isolated(original):
    uid_map = Path("/proc/self/uid_map").read_text().split()
    return (os.readlink("/proc/self/ns/net") != original
            and socket.if_nameindex() == [(1, "lo")]
            and len(uid_map) == 3 and uid_map[0] == "0"
            and uid_map[1] != "0" and uid_map[2] == "1")


def fixture():
    sockets = [socket.create_connection(LOCAL, timeout=10) for _ in range(4)]
    ports = [s.getsockname()[1] for s in sockets]
    entry = Path(str(os.getpid()))
    entry.write_text(json.dumps(ports))
    entry.rename(entry.with_suffix(".json"))
    for _ in range(600):  # limit the lifetime of a fixture if interrupted
        for conn in sockets:
            conn.sendall(b"ok")
        time.sleep(.25)


seen = {}


class Receiver(socketserver.BaseRequestHandler):
    def handle(self):
        while self.request.recv(128):
            seen[self.client_address[1]] = time.monotonic()


def running(folder):
    return {int(p.stem): json.loads(p.read_text()) for p in Path(folder).glob("*.json")
            if Path("/proc", p.stem).exists()}


def wait_healthy(folder, exclude=()):
    deadline = time.monotonic() + 17
    while time.monotonic() < deadline:
        active = running(folder)
        if (len(active) == 2 and set(active).isdisjoint(exclude)
                and all(seen.get(p, 0) > time.monotonic() - 1 for group in active.values() for p in group)):
            return active
        time.sleep(.1)
    raise TimeoutError("Expected two working replicas with four active streams each")


def drop(ports):
    for port in ports:
        subprocess.run(["tc", "filter", "add", "dev", "lo", "parent", "1:", "protocol",
                        "ip", "prio", "1", "u32", "match", "ip", "protocol", "6", "0xff",
                        "match", "ip", "sport", str(port), "0xffff",
                        "match", "ip", "dport", "7844", "0xffff", "flowid", "1:3"], check=True)


def exercise(folder, original):
    with subprocess.Popen([sys.executable, "-I", "-B", str(GUARD),
                           sys.executable, "-I", "-B", str(HERE), "fixture", original],
                          cwd=folder) as supervisor:
        try:
            replicas = wait_healthy(folder)
            time.sleep(21)  # normal launch backoff must have elapsed
            a, b = replicas
            first, *rest = replicas[a]
            drop([first])
            time.sleep(8)
            assert seen[first] < time.monotonic() - 6
            assert all(seen[p] > time.monotonic() - 1 for p in rest + replicas[b])
            assert running(folder) == replicas
            print("PASS one stalled socket did not restart either connector", flush=True)

            started = time.monotonic()
            drop(rest)
            same_host = wait_healthy(folder, [a])
            assert b in same_host
            print("PASS only the affected replica replaced in %.1fs" % (time.monotonic() - started), flush=True)
            time.sleep(21)
            started = time.monotonic()
            drop([p for group in same_host.values() for p in group])
            final = wait_healthy(folder, same_host)
            print("PASS both stalled replicas replaced in %.1fs" % (time.monotonic() - started), flush=True)
        finally:
            supervisor.terminate()
            supervisor.wait(timeout=8)
        assert supervisor.returncode == 0 and len(final) == 2 and not running(folder)
        print("PASS graceful shutdown collected both children", flush=True)


def main():
    if not sys.platform.startswith("linux") or not __debug__:
        raise SystemExit("Use a Linux Python interpreter with assertions enabled.")
    if len(sys.argv) == 1:
        if os.geteuid() == 0 or not GUARD.is_file():
            raise SystemExit("Run as a regular user in the project root.")
        return subprocess.call(["unshare", "--user", "--map-root-user", "--net", "--",
                                sys.executable, "-I", "-B", str(HERE), "test",
                                os.readlink("/proc/self/ns/net")])
    mode, original = sys.argv[1:]
    if not isolated(original):
        raise SystemExit("Refusing to touch the host network.")
    if mode == "fixture":
        return fixture()
    if mode != "test" or "UP" in json.loads(subprocess.check_output(["ip", "-j", "link"]))[0]["flags"]:
        raise SystemExit("Expected a new, empty network namespace.")
    subprocess.run(["ip", "link", "set", "lo", "up"], check=True)
    subprocess.run(["tc", "qdisc", "add", "dev", "lo", "root", "handle", "1:",
                    "prio", "bands", "3", "priomap", *(["0"] * 16)], check=True)
    subprocess.run(["tc", "qdisc", "add", "dev", "lo", "parent", "1:3",
                    "handle", "30:", "netem", "loss", "100%"], check=True)
    with tempfile.TemporaryDirectory() as folder, socketserver.ThreadingTCPServer(LOCAL, Receiver) as server:
        server.daemon_threads = True
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            exercise(folder, original)
        finally:
            server.shutdown()


if __name__ == "__main__":
    sys.exit(main())
