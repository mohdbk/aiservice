#!/usr/bin/env python3
"""Release a new version of HRMS and the Careers Portal.

    python3 scripts/release.py patch          1.4.2 -> 1.4.3  (fixes)
    python3 scripts/release.py minor          1.4.2 -> 1.5.0  (new features)
    python3 scripts/release.py major          1.4.2 -> 2.0.0  (changes that need work on the servers)
    python3 scripts/release.py 1.5.0          a given version
    add --push to push the commit and the tag (GitLab CI then builds and publishes the images)

    python3 scripts/release.py --check        CI: the apps' versions match VERSION

It sets VERSION and the two web apps' package.json versions, turns the "Unreleased" part of CHANGELOG.md into the
new version's notes, commits "Release X.Y.Z" and tags it vX.Y.Z. Run it on an up-to-date main with nothing
uncommitted.
"""
import datetime
import json
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
VERSION_FILE = ROOT / "VERSION"
PACKAGES = [ROOT / "hrms/web/package.json", ROOT / "portal/web/package.json"]
CHANGELOG = ROOT / "CHANGELOG.md"
SEMVER = re.compile(r"^(\d+)\.(\d+)\.(\d+)$")


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True).stdout.strip()


def current() -> str:
    v = VERSION_FILE.read_text(encoding="utf-8").strip()
    if not SEMVER.match(v):
        sys.exit(f"VERSION holds '{v}', not a version like 1.2.3")
    return v


def check() -> None:
    v, bad = current(), []
    for p in PACKAGES:
        pv = json.loads(p.read_text(encoding="utf-8"))["version"]
        if pv != v:
            bad.append(f"{p.relative_to(ROOT)} has {pv}")
    if f"## {v}" not in CHANGELOG.read_text(encoding="utf-8"):
        bad.append(f"CHANGELOG.md has no '## {v}' section")
    if bad:
        sys.exit(f"VERSION is {v}, but " + "; ".join(bad) + ". Use scripts/release.py to change versions.")
    print(f"version {v}: VERSION, package.json files and CHANGELOG.md agree")


def next_version(v: str, how: str) -> str:
    if SEMVER.match(how):
        return how
    major, minor, patch = map(int, SEMVER.match(v).groups())
    if how == "major":
        return f"{major + 1}.0.0"
    if how == "minor":
        return f"{major}.{minor + 1}.0"
    if how == "patch":
        return f"{major}.{minor}.{patch + 1}"
    sys.exit(__doc__)


def main() -> None:
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if "--check" in sys.argv:
        return check()
    if len(args) != 1:
        sys.exit(__doc__)
    old = current()
    new = next_version(old, args[0])
    if tuple(map(int, new.split("."))) <= tuple(map(int, old.split("."))):
        sys.exit(f"{new} is not after the current version {old}")
    if git("status", "--porcelain"):
        sys.exit("There are uncommitted changes: commit or stash them first.")
    if git("rev-parse", "--abbrev-ref", "HEAD") != "main":
        sys.exit("Release from the main branch.")
    if git("tag", "-l", f"v{new}"):
        sys.exit(f"The tag v{new} already exists.")

    log = CHANGELOG.read_text(encoding="utf-8")
    m = re.search(r"^## Unreleased\n(.*?)(?=^## )", log, re.S | re.M)
    notes = m.group(1).strip() if m else ""
    if not notes:
        sys.exit("CHANGELOG.md has nothing under '## Unreleased': write what changed first.")
    today = datetime.date.today().isoformat()
    log = log.replace(m.group(0), f"## Unreleased\n\n## {new} ({today})\n\n{notes}\n\n", 1)
    CHANGELOG.write_text(log, encoding="utf-8")

    VERSION_FILE.write_text(new + "\n", encoding="utf-8")
    for p in PACKAGES:
        text = p.read_text(encoding="utf-8")
        p.write_text(re.sub(r'"version":\s*"[^"]+"', f'"version": "{new}"', text, count=1), encoding="utf-8")

    git("add", "VERSION", "CHANGELOG.md", *[str(p) for p in PACKAGES])
    git("commit", "-m", f"Release {new}")
    git("tag", "-a", f"v{new}", "-m", f"Release {new}\n\n{notes}")
    print(f"{old} -> {new}: committed and tagged v{new}")
    if "--push" in sys.argv:
        git("push", "origin", "main", f"v{new}")
        print("pushed: the pipeline builds and publishes the images for this tag")
    else:
        print(f"push with: git push origin main v{new}")


if __name__ == "__main__":
    main()
