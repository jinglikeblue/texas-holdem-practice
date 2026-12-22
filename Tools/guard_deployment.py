"""Keep this checkout's deployment addresses out of Git. Install with 'install'."""

import ipaddress
from pathlib import Path
import re
import shlex
import subprocess
import sys


def git(*args, data=None):
    return subprocess.check_output(["git", *args], input=data, stderr=subprocess.PIPE)


def git_path(name):
    return Path(git("rev-parse", "--git-path", name).decode().strip())


def load_targets():
    # This file is local to the repository, including its linked worktrees.
    host, address, *aliases = git_path("info/holdem-deploy").read_text("ascii").lower().splitlines()
    if not re.fullmatch(r"(?:[a-z0-9-]+\.)+[a-z]{2,}", host):
        raise ValueError("Invalid host")
    ipaddress.ip_address(address)
    return {name.removeprefix("www.").encode("ascii") for name in [host, address, *aliases] if name}


def check(raw, area):
    # Match mixed case, UTF-16 text, escaped dots and URL-encoded dots as well.
    text = raw.lower().replace(b"\0", b"").replace(b"\\.", b".").replace(b"%2e", b".")
    text = text.replace(b"[.]", b".").replace(b"\\u002e", b".")
    if any(target in text for target in targets):
        sys.exit(f"Blocked: deployment address in {area}. Remove it or use a placeholder.")


def check_objects(ids):
    # Read Git objects, not working copies. Raw trees include file names and raw
    # commits/tags include messages. A single batch avoids per-file subprocesses.
    with subprocess.Popen(["git", "cat-file", "--batch"], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, stderr=subprocess.DEVNULL) as batch:
        try:
            for oid in set(ids):
                batch.stdin.write(oid + b"\n")
                batch.stdin.flush()
                _, kind, size = batch.stdout.readline().split()
                remaining = int(size)
                tail = b""
                while remaining:
                    chunk = batch.stdout.read(min(remaining, 1024 * 1024))
                    if not chunk:
                        raise EOFError
                    block = tail + chunk
                    check(block, kind.decode("ascii") + " " + oid[:10].decode("ascii"))
                    # Include matches spanning a chunk boundary, even in UTF-16.
                    tail = block[-2048:]
                    remaining -= len(chunk)
                if batch.stdout.read(1) != b"\n":
                    raise EOFError
        finally:
            batch.stdin.close()
            batch.stdout.close()
        if batch.wait():
            raise OSError


def check_index():
    ids = set()
    for entry in git("ls-files", "--stage", "-z").split(b"\0"):
        if not entry:
            continue
        meta, name = entry.split(b"\t", 1)
        check(name, "staged path")
        mode, oid, _ = meta.split()
        if mode != b"160000":  # Submodule commits live in a separate repository.
            ids.add(oid)
    check_objects(ids)


def check_push():
    # Use only the tips being sent. Local editor snapshots are not branch history.
    tips = set()
    for line in sys.stdin.buffer:
        local, oid, remote, _ = line.split()
        if not oid.strip(b"0"):  # Deleting a remote ref sends no new objects.
            continue
        if local.startswith(b"refs/codex/") or remote.startswith(b"refs/codex/"):
            sys.exit("Blocked: local editor snapshot in push.")
        check(remote, "remote ref name")
        tips.add(oid)
    if tips:
        check_objects(git("rev-list", "--objects", "--no-object-names", "--stdin",
                          data=b"\n".join(tips) + b"\n").splitlines())


def install():
    # A local copy keeps the checks working across branch changes. Never replace
    # a third-party hook or activate code from a subsequently checked-out branch.
    hooks = git_path("hooks").resolve()
    if hooks != (Path(git("rev-parse", "--git-common-dir").decode().strip()).resolve() / "hooks"):
        sys.exit("Custom hooks directory detected. Keep the existing hooks.")
    marker = b"# Holdem deployment privacy guard\n"
    python = shlex.quote(Path(sys.executable).as_posix())
    scripts = {}
    for name in ("pre-commit", "pre-merge-commit", "commit-msg", "pre-push"):
        command = f'exec {python} -I "$(dirname "$0")/holdem-privacy.py" {name} "$@"\n'
        scripts[hooks / name] = b"#!/bin/sh\n" + marker + command.encode()
    scripts[hooks / "holdem-privacy.py"] = marker + Path(__file__).read_bytes()
    for path in scripts:
        if path.is_symlink() or (path.exists() and marker not in path.read_bytes()[:80]):
            sys.exit("Existing hook found. No hooks replaced.")
    hooks.mkdir(exist_ok=True)
    for path, body in scripts.items():
        path.write_bytes(body)
        path.chmod(0o755)


if __name__ == "__main__":
    try:
        targets = load_targets()
        action = sys.argv[1]
        if action == "install":
            install()
        elif action in ("pre-commit", "pre-merge-commit"):
            check_index()
        elif action == "commit-msg":
            check(Path(sys.argv[2]).read_bytes(), "commit message")
            for ident in ("GIT_AUTHOR_IDENT", "GIT_COMMITTER_IDENT"):
                check(git("var", ident), "commit identity")
        elif action == "pre-push":
            check_push()
        else:
            raise ValueError
    except (OSError, ValueError, IndexError, EOFError, subprocess.CalledProcessError):
        sys.exit("Deployment privacy check could not run. Check Git and the local info/holdem-deploy file.")
