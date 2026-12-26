"""Check the publication guard with a fake unit manager. No DNS, network or user units."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
from unittest.mock import Mock

import pytest

pytestmark = pytest.mark.skipif(not sys.platform.startswith("linux") or os.getuid() == 0,
                                reason="the installer targets unprivileged Linux user services")


def test_conditional_tunnel(tmp_path):
    src = Path(__file__).resolve().parents[1] / "tunnel.sh"
    shutil.copyfile(src, tmp_path / "tunnel.sh")
    for folder in ("config", "services", "bin", "cache", "runtime", "deploy"):
        (tmp_path / folder).mkdir()
    envfile = tmp_path / "config/api.env"
    envfile.write_text("PACT_CLOUDFLARED=0\n")
    (tmp_path / "services/pactlock-api.service").touch()
    log = tmp_path / "calls"
    env = dict(os.environ, PATH=str(tmp_path / "bin") + os.pathsep + os.environ["PATH"])
    env.pop("PACT_TUNNEL_PROTOCOL", None)

    def exe(name, command):
        path = tmp_path / name
        path.write_text("#!/bin/sh\nset -eu\n" + command + "\n")
        path.chmod(0o700)

    exe("bin/systemctl", 'echo "$@" >>calls')
    exe("bin/curl", 'echo "curl $*" >>calls; case "$*" in *127.0.0.1:18761/healthz) exit 0;; *) exit 77;; esac')

    def run(*args):
        return subprocess.run(["bash", "tunnel.sh", *args], cwd=tmp_path,
                              env=env, capture_output=True, text=True)

    token = tmp_path / "config/tunnel.token"
    token.write_text("test-only-do-not-log")
    assert run().returncode == 2
    assert run("--other").returncode == 2
    env["PACT_TUNNEL_PROTOCOL"] = "http2 --bad"
    assert run("--school-approved").returncode == 2
    env.pop("PACT_TUNNEL_PROTOCOL")
    token.unlink()
    assert run("--school-approved").returncode != 0
    assert "curl" not in log.read_text()
    assert "restart" not in log.read_text()
    assert envfile.read_text() == "PACT_CLOUDFLARED=0\n"
    token.write_text("test-only-do-not-log")
    token.chmod(0o644)
    cached = tmp_path / "cache/cloudflared-linux-amd64-2026.12.2"
    cached.write_text("corrupt binary")
    assert run("--school-approved").returncode != 0
    assert not (tmp_path / "runtime/cloudflared").exists()
    assert "restart" not in log.read_text()
    exe("runtime/cloudflared", '[ "$*" = "tunnel run --help" ] && echo --token-file')
    assert run("--school-approved").returncode != 0
    assert "restart" not in log.read_text()
    shutil.copyfile(src.parent / "deploy/tunnel_guard.py", tmp_path / "deploy/tunnel_guard.py")
    assert run("--school-approved").returncode == 0
    assert token.stat().st_mode & 0o777 == 0o600
    config = (tmp_path / "services/pactlock-tunnel.service").read_text()
    assert "--token-file" in config
    assert "--protocol http2 run" in config
    assert "ExecStart=/usr/bin/python3 -I -B" in config
    assert "deploy/tunnel_guard.py" in config and "KillMode=mixed" in config
    assert token.read_text() not in config + log.read_text()
    assert envfile.read_text() == "PACT_CLOUDFLARED=1\n"
    for transport in ("quic", "auto"):
        env["PACT_TUNNEL_PROTOCOL"] = transport
        assert run("--school-approved").returncode == 0
        config = (tmp_path / "services/pactlock-tunnel.service").read_text()
        assert f"--protocol {transport} run" in config
        assert "tunnel_guard" not in config
    assert log.read_text().count("restart pactlock-api.service") == 1
    assert run("stop").returncode == 0
    assert log.read_text().count("restart pactlock-api.service") == 2
    assert envfile.read_text() == "PACT_CLOUDFLARED=0\n"


@pytest.fixture
def guard(monkeypatch):
    monkeypatch.syspath_prepend(str(Path(__file__).resolve().parents[1] / "deploy"))
    import tunnel_guard
    return tunnel_guard


def test_only_own_stalled_edge_sockets_trigger_reconnect(guard, tmp_path):
    (tmp_path / "net").mkdir()
    (tmp_path / "fd").mkdir()
    for n in range(11, 16):
        (tmp_path / "fd" / str(n)).symlink_to(f"socket:[{n}]")

    def row(inode, retries, queue=90, port=7844, state="01"):
        return (f"0: 0100007F:FA00 0100007F:{port:04X} {state} {queue:08X}:00000000 "
                f"01:00000000 {retries:08X} 1000 0 {inode} 3 0 33\n")

    table = tmp_path / "net/tcp"
    table.write_text(row(233, 7) + row(13, 7, port=18761) + row(14, 7, state="04"))
    assert not guard.stalled_edges(tmp_path)
    table.write_text(row(11, 6) + row(12, 7) + row(233, 0))
    assert guard.stalled_edges(tmp_path) == {"11", "12"}
    v6 = tmp_path / "net/tcp6"
    for healthy in (row(15, 2), row(15, 0), row(15, 7, queue=0)):
        v6.write_text(healthy)
        assert not guard.stalled_edges(tmp_path)
    v6.write_text(row(15, 3))
    assert guard.stalled_edges(tmp_path) == {"11", "12", "15"}


def test_stall_must_persist_on_the_same_sockets(guard, monkeypatch):
    child, replacement = Mock(pid=101), Mock(pid=102)
    child.poll.return_value = replacement.poll.return_value = None
    child.wait.side_effect = [subprocess.TimeoutExpired("connector", 1), -9]
    sample = Mock(side_effect=[{"8"}, {"9"}, OSError(), {"9"}, set(), {"9"}, {"9"}])
    monkeypatch.setattr(guard, "stalled_edges", sample)
    launch = Mock(return_value=replacement)
    monkeypatch.setattr(guard.subprocess, "Popen", launch)
    slot = guard.Replica("A", child=child)
    for now in range(0, 12, 2):
        slot.tick(["test-only"], now)
        child.terminate.assert_not_called()
    slot.tick(["test-only"], 12)
    child.terminate.assert_called_once()
    child.kill.assert_called_once()
    launch.assert_called_once_with(["test-only"])
    assert slot.child is replacement
    assert not slot.previous


def test_connector_exit_backoff_and_independent_replica(guard, monkeypatch):
    a, b, replacement = Mock(pid=21), Mock(pid=22), Mock(pid=23)
    a.poll.return_value = 1
    b.poll.return_value = None
    launch = Mock(side_effect=[a, b, replacement])
    monkeypatch.setattr(guard.subprocess, "Popen", launch)
    monkeypatch.setattr(guard, "stalled_edges", lambda proc: frozenset())
    first, second = guard.Replica("A"), guard.Replica("B", start_after=5)
    for now in (0, 2, 6, 18):
        for replica in (first, second):
            replica.tick(["test-only"], now)
    assert launch.call_count == 2
    assert first.child is None and second.child is b
    first.tick(["test-only"], 20)
    assert first.child is replacement
    b.terminate.assert_not_called()


def test_real_replica_restart_and_clean_shutdown(guard, tmp_path):
    # Run disposable local children. An unexpected exit of A must not take
    # down B, and explicit shutdown must collect both children without respawn.
    fixture = tmp_path / "fake.py"
    fixture.write_text(
        "import os, pathlib, time\n"
        "pathlib.Path(str(os.getpid())).touch()\n"
        "try:\n"
        "    with open('first', 'x') as out: out.write(str(os.getpid()))\n"
        "except FileExistsError: pass\n"
        "else:\n"
        "    for _ in range(500):\n"
        "        if pathlib.Path('exit').exists(): raise SystemExit(1)\n"
        "        time.sleep(.02)\n"
        "time.sleep(45)\n"
    )
    check = (
        "import sys, time, types, tunnel_guard as g\n"
        "g.time = types.SimpleNamespace(sleep=lambda n: time.sleep(n / 80), "
        "monotonic=lambda: time.monotonic() * 80)\n"
        "g.run(sys.argv[1:])\n"
    )
    script = Path(guard.__file__).resolve().parent
    env = dict(os.environ, PYTHONPATH=str(script))
    proc = subprocess.Popen([sys.executable, "-B", "-c", check, sys.executable, str(fixture)],
                            cwd=tmp_path, env=env)

    def children(count):
        for _ in range(250):
            pids = {int(f.name) for f in tmp_path.iterdir() if f.name.isdecimal()}
            if len(pids) >= count:
                return pids
            time.sleep(.02)
        pytest.fail("guard did not start expected connector fixtures")

    try:
        originals = children(2)
        (tmp_path / "exit").touch()
        seen = children(3)
        first = int((tmp_path / "first").read_text())
        assert len(seen) == 3 and first in originals
        assert not Path(f"/proc/{first}").exists()
        assert all(Path(f"/proc/{pid}").exists() for pid in seen - {first})
    finally:
        proc.terminate()
        proc.wait(timeout=5)
    assert proc.returncode == 0
    assert all(not Path(f"/proc/{pid}").exists() for pid in seen)
