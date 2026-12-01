#!/usr/bin/env python3
"""Проверки scenarios.py: каждая точная находка срабатывает и не срабатывает зря.

    python3 -m unittest discover -s .agents/skills/openspec-edit-artifacts/scripts
"""
import pathlib, sys, tempfile, unittest

sys.path.insert(0, str(pathlib.Path(__file__).parent))
import scenarios  # noqa: E402

GOOD = """## ADDED Requirements

### Requirement: Настройка поверхности

Редактор SHALL позволять задавать поверхность.

#### Scenario: Вертикальная поверхность

- **WHEN** пользователь задаёт вертикальную поверхность
- **THEN** редактор показывает результат
"""


def findings(text):
    with tempfile.TemporaryDirectory() as directory:
        spec = pathlib.Path(directory) / "spec.md"
        spec.write_text(text, encoding="utf-8")
        requirements, entries = scenarios.parse(spec)
        return scenarios.check("capability", requirements, entries)


class ScenarioChecks(unittest.TestCase):
    def test_correct_spec_has_no_findings(self):
        self.assertEqual(findings(GOOD), [])

    def test_requirement_without_scenario(self):
        text = GOOD + "\n### Requirement: Расчёт по сетке\n\nЯдро SHALL считать.\n"
        self.assertEqual(len(findings(text)), 1)
        self.assertIn("требование без сценария — Расчёт по сетке", findings(text)[0])

    def test_removed_requirement_without_scenario(self):
        text = GOOD + """
## REMOVED Requirements

### Requirement: Расчёт по сетке

**Reason**: Способ расчёта выведен из эксплуатации.
**Migration**: Ранее сохранённые результаты остаются доступны.
"""
        self.assertEqual(findings(text), [])

        text += """
## MODIFIED Requirements

### Requirement: Расчёт освещённости

Ядро SHALL рассчитывать освещённость по точкам.
"""
        self.assertEqual(findings(text), [
            "capability: требование без сценария — Расчёт освещённости",
        ])

    def test_duplicate_scenario_titles(self):
        text = GOOD + """
#### Scenario: Вертикальная поверхность

- **WHEN** пользователь повторяет сценарий
- **THEN** заголовок совпадает с прежним
"""
        self.assertEqual(len(findings(text)), 1)
        self.assertIn("2 сценария с одинаковым заголовком", findings(text)[0])

    def test_scenario_without_then(self):
        text = GOOD.replace("- **THEN** редактор показывает результат", "")
        self.assertEqual(len(findings(text)), 1)
        self.assertIn("сценарий без THEN", findings(text)[0])

    def test_scenario_without_when_and_then(self):
        text = """## ADDED Requirements

### Requirement: Настройка поверхности

Редактор SHALL позволять задавать поверхность.

#### Scenario: Пустой сценарий

Описание без структуры.
"""
        self.assertIn("сценарий без WHEN и без THEN", findings(text)[0])

    def test_inline_markers_are_not_steps(self):
        text = GOOD.replace(
            "- **WHEN** пользователь задаёт вертикальную поверхность\n"
            "- **THEN** редактор показывает результат",
            "- Упоминание **WHEN** и **THEN** в описании.",
        )
        self.assertEqual(findings(text), [
            "capability: сценарий без WHEN и без THEN — Вертикальная поверхность",
        ])

    def test_scenario_body_stops_at_next_requirement(self):
        """WHEN следующего требования не должен засчитываться предыдущему сценарию."""
        text = """## ADDED Requirements

### Requirement: Первое

Редактор SHALL что-то делать.

#### Scenario: Без условий

Описание без структуры.

### Requirement: Второе

Ядро SHALL считать.

#### Scenario: С условиями

- **WHEN** условие выполнено
- **THEN** результат получен
"""
        result = findings(text)
        self.assertEqual(len(result), 1)
        self.assertIn("Без условий", result[0])


if __name__ == "__main__":
    unittest.main()
