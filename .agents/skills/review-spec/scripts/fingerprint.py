#!/usr/bin/env python3
"""Fingerprint review inputs without modifying the repository or Git state."""

import argparse
import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys


def fingerprint(root: Path, change: str, extras: list[Path]) -> tuple[str, int]:
    root = root.resolve(strict=True)
    if not re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", change):
        raise ValueError(f"Недопустимое имя изменения: {change}")
    change_dir = root / "openspec" / "changes" / change
    if change_dir.is_symlink() or not change_dir.is_dir():
        raise ValueError(f"Каталог изменения недоступен: {change_dir}")
    receipt = change_dir / ".review-spec-receipt.md"
    env = {**os.environ, "GIT_OPTIONAL_LOCKS": "0"}
    top = subprocess.run(
        ["git", "-C", str(root), "rev-parse", "--show-toplevel"],
        check=True, stdout=subprocess.PIPE, env=env,
    )
    if Path(os.fsdecode(top.stdout).strip()).resolve(strict=True) != root:
        raise ValueError(f"Укажите корень Git-репозитория: {root}")
    staged = subprocess.run(
        ["git", "-C", str(root), "ls-files", "--stage", "-z"],
        check=True, stdout=subprocess.PIPE, env=env,
    )
    if any(entry.startswith(b"160000 ") for entry in staged.stdout.split(b"\0")):
        raise ValueError("Субмодули не поддерживаются для повторного использования ревью")
    result = subprocess.run(
        ["git", "-C", str(root), "ls-files", "--cached", "--others", "--exclude-standard", "-z"],
        check=True, stdout=subprocess.PIPE, env=env,
    )
    paths = {root / os.fsdecode(name) for name in result.stdout.split(b"\0") if name}

    def collect(path: Path) -> None:
        if path == receipt:
            return
        if path.is_symlink():
            raise ValueError(f"Символическая ссылка не поддерживается: {path}")
        if path.is_dir():
            paths.add(path)
            for child in sorted(path.iterdir()):
                collect(child)
        elif path.is_file():
            paths.add(path)
        else:
            raise ValueError(f"Источник не найден или имеет неподдерживаемый тип: {path}")

    for required in (root / ".agents", root / "openspec", root / "AGENTS.md", root / "ROADMAP.md"):
        collect(required)
    for extra in extras:
        if extra.resolve(strict=False) == receipt:
            raise ValueError("Отчёт ревью не является источником требований")
        if extra.is_symlink():
            raise ValueError(f"Символическая ссылка не поддерживается: {extra}")
        collect(extra.resolve(strict=False))

    digest = hashlib.sha256()
    for path in sorted(paths - {receipt}, key=lambda value: os.fsencode(str(value))):
        name = os.fsencode(str(path))
        if path.is_symlink():
            raise ValueError(f"Символическая ссылка не поддерживается: {path}")
        if not path.exists():
            value = b"missing"
        elif path.is_dir():
            value = b"directory"
        elif path.is_file():
            value = b"file:" + hashlib.sha256(path.read_bytes()).digest()
        else:
            raise ValueError(f"Неподдерживаемый тип источника: {path}")
        digest.update(len(name).to_bytes(8, "big"))
        digest.update(name)
        digest.update(len(value).to_bytes(8, "big"))
        digest.update(value)
    return digest.hexdigest(), len(paths - {receipt})


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True, type=Path)
    parser.add_argument("--change", required=True)
    parser.add_argument("--extra", action="append", default=[], type=Path)
    args = parser.parse_args()
    try:
        digest, count = fingerprint(args.root, args.change, args.extra)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        print(f"Не удалось составить отпечаток: {error}", file=sys.stderr)
        return 1
    print(f"sha256={digest} paths={count}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
