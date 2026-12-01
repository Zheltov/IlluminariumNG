#!/usr/bin/env python3
"""Инвентарь сценариев изменения OpenSpec и механические проверки покрытия.

Скрипт намеренно НЕ угадывает, какая задача покрывает какой сценарий: дельты спек
написаны на языке поведения, а задачи — на языке реализации, общих слов у них мало
по построению. Инвентарь — это рабочий список, сопоставление делается чтением.

    python3 scenarios.py openspec/changes/<имя> [--list]

Точные проверки:
  1. требование без сценария вне раздела REMOVED Requirements;
  2. два сценария с одинаковым заголовком внутри одной способности;
  3. сценарий без шага WHEN или без шага THEN.
"""
import pathlib, re, sys, collections

REQ = "### Requirement:"
SCEN = "#### Scenario:"
REMOVED = "## REMOVED Requirements"
STEP = re.compile(
    r"^[ \t]*(?:[-+*][ \t]+)?\*\*(WHEN|THEN)\*\*(?=[ \t:]|$)",
    re.IGNORECASE | re.MULTILINE,
)


def parse(path):
    """Требования с признаком обязательности сценария и сценарии в порядке файла."""
    requirements, entries = [], []
    requires_scenario = True
    req, body = None, None
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.startswith("## "):
            requires_scenario = line.rstrip() != REMOVED
            req, body = None, None
        elif line.startswith(SCEN):
            body = []
            entries.append((req, line[len(SCEN):].strip(), body))
        elif line.startswith(REQ):
            req, body = line[len(REQ):].strip(), None
            requirements.append((req, requires_scenario))
        elif body is not None:
            body.append(line)
    return requirements, entries


def check(cap, requirements, entries):
    findings = []
    with_scenario = {r for r, _, _ in entries}
    for title, requires_scenario in requirements:
        if requires_scenario and title not in with_scenario:
            findings.append(f"{cap}: требование без сценария — {title}")
    for title, n in collections.Counter(s for _, s, _ in entries).items():
        if n > 1:
            findings.append(f"{cap}: {n} сценария с одинаковым заголовком — {title}")
    for _, title, body in entries:
        steps = {step.upper() for step in STEP.findall("\n".join(body))}
        missing = [name for name in ("WHEN", "THEN") if name not in steps]
        if missing:
            findings.append(f"{cap}: сценарий без {' и без '.join(missing)} — {title}")
    return findings


def main(root, show_list):
    root = pathlib.Path(root)
    if not root.is_dir():
        sys.exit(f"не каталог: {root}")
    specs = sorted(root.glob("specs/**/spec.md"))
    if not specs:
        sys.exit(f"нет specs/**/spec.md в {root}")
    tasks_path = root / "tasks.md"
    tasks = [l for l in tasks_path.read_text(encoding="utf-8").split("\n")
             if l.startswith("- [")] if tasks_path.exists() else []

    total, findings = 0, []
    for p in specs:
        cap = p.parent.relative_to(root / "specs").as_posix()
        requirements, entries = parse(p)
        total += len(entries)
        by_req = collections.Counter(r for r, _, _ in entries)

        print(f"\n{cap}  —  сценариев: {len(entries)}, требований: {len(requirements)}")
        for title, _ in requirements:
            print(f"    {by_req.get(title, 0):>2}  {title}")
            if show_list:
                for r, s, _ in entries:
                    if r == title:
                        print(f"          · {s}")
        findings += check(cap, requirements, entries)

    print(f"\nвсего сценариев: {total}, задач: {len(tasks)}")
    print(f"\n--- точные находки ({len(findings)}) ---")
    for f in findings:
        print(f"  {f}")
    if not findings:
        print("  нет")
    print("\nЗапусти с --list, чтобы увидеть заголовки всех сценариев, и сверь их "
          "с tasks.md чтением.\nНичто здесь не доказывает, что сценарий покрыт.")


if __name__ == "__main__":
    a = sys.argv[1:]
    main(next((x for x in a if not x.startswith("-")), "."), "--list" in a)
