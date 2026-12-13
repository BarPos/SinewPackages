"""Checks every packages/<name>/package.toml: required fields, versions, and that each archive's SHA-256 matches."""

import hashlib
import pathlib
import re
import sys
import tomllib
import urllib.request

NAME = re.compile(r"^[A-Za-z][A-Za-z0-9_-]*$")
VERSION = re.compile(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$")
SHA256 = re.compile(r"^[0-9a-f]{64}$")


def check(path: pathlib.Path, download: bool) -> list[str]:
    problems = []
    try:
        entry = tomllib.loads(path.read_text(encoding="utf-8"))
    except tomllib.TOMLDecodeError as error:
        return [f"{path}: not valid TOML: {error}"]

    folder = path.parent.name
    if entry.get("name") != folder:
        problems.append(f"{path}: name must be '{folder}', the folder's name")
    if not NAME.match(str(entry.get("name", ""))):
        problems.append(f"{path}: the name may only use letters, digits, '-' and '_', starting with a letter")
    if entry.get("kind", "sinew") not in ("sinew", "plugin"):
        problems.append(f"{path}: kind must be 'sinew' or 'plugin'")

    seen = set()
    for version in entry.get("versions", []):
        number = str(version.get("version", ""))
        where = f"{path}: version {number or '?'}"
        if not VERSION.match(number):
            problems.append(f"{where}: not a version such as 1.2.3")
        if number in seen:
            problems.append(f"{where}: listed twice")
        seen.add(number)
        sha = str(version.get("sha256", ""))
        if not SHA256.match(sha):
            problems.append(f"{where}: sha256 must be 64 lowercase hex digits")
        url = str(version.get("url", ""))
        if not url.startswith("https://"):
            problems.append(f"{where}: url must start with https://")
        elif download and SHA256.match(sha):
            try:
                with urllib.request.urlopen(url, timeout=60) as response:
                    actual = hashlib.sha256(response.read()).hexdigest()
                if actual != sha:
                    problems.append(f"{where}: the archive's SHA-256 is {actual}, not {sha}")
            except OSError as error:
                problems.append(f"{where}: could not download {url}: {error}")
    return problems


def main() -> int:
    download = "--no-download" not in sys.argv
    files = sorted(pathlib.Path("packages").glob("*/package.toml"))
    problems = [p for f in files for p in check(f, download)]
    for problem in problems:
        print(problem)
    print(f"checked {len(files)} package{'s' if len(files) != 1 else ''}: {'ok' if not problems else f'{len(problems)} problem(s)'}")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
