import importlib.util
from pathlib import Path
import subprocess
import tempfile
import unittest


spec = importlib.util.spec_from_file_location("review_fingerprint", Path(__file__).with_name("fingerprint.py"))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class FingerprintTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        subprocess.run(["git", "init", "-q", str(self.root)], check=True)
        for name in (".agents", "openspec"):
            (self.root / name).mkdir()
        (self.root / "openspec" / "changes" / "example").mkdir(parents=True)
        for name in ("AGENTS.md", "ROADMAP.md", "code.cs"):
            (self.root / name).write_text(name)
        subprocess.run(["git", "-C", str(self.root), "add", "AGENTS.md", "ROADMAP.md", "code.cs"], check=True)

    def snapshot(self, *extras):
        return module.fingerprint(self.root, "example", list(extras))[0]

    def test_content_addition_deletion_and_reversion(self):
        before = self.snapshot()
        self.assertEqual(before, self.snapshot())
        path = self.root / "code.cs"
        path.write_text("изменено")
        self.assertNotEqual(before, self.snapshot())
        path.write_text("code.cs")
        self.assertEqual(before, self.snapshot())
        added = self.root / "new.cs"
        added.write_text("new")
        self.assertNotEqual(before, self.snapshot())
        added.unlink()
        self.assertEqual(before, self.snapshot())
        path.unlink()
        self.assertNotEqual(before, self.snapshot())

    def test_ignored_review_inputs_and_extra_paths(self):
        (self.root / ".gitignore").write_text("ignored/\n.agents/\n")
        before = self.snapshot()
        skill = self.root / ".agents" / "role.md"
        skill.write_text("first")
        self.assertNotEqual(before, self.snapshot())
        skill.unlink()
        ignored = self.root / "ignored"
        ignored.mkdir()
        (ignored / "data.txt").write_text("first")
        self.assertEqual(before, self.snapshot())
        with_extra = self.snapshot(ignored)
        (ignored / "data.txt").write_text("second")
        self.assertNotEqual(with_extra, self.snapshot(ignored))
        with self.assertRaises(ValueError):
            self.snapshot(self.root / "missing")

    def test_rejects_non_root_and_symlinks(self):
        with self.assertRaises(ValueError):
            module.fingerprint(self.root / ".agents", "example", [])
        (self.root / ".agents" / "link").symlink_to(self.root / "code.cs")
        with self.assertRaises(ValueError):
            self.snapshot()

    def test_receipt_does_not_invalidate_its_own_snapshot(self):
        before = self.snapshot()
        receipt = self.root / "openspec" / "changes" / "example" / ".review-spec-receipt.md"
        receipt.write_text("одобренный отчёт")
        self.assertEqual(before, self.snapshot())
        receipt.write_text("дополненный отчёт")
        self.assertEqual(before, self.snapshot())
        with self.assertRaises(ValueError):
            self.snapshot(receipt)
        with self.assertRaises(ValueError):
            module.fingerprint(self.root, "../example", [])

    def test_rejects_submodule_without_hashing_its_contents(self):
        subprocess.run(
            ["git", "-C", str(self.root), "update-index", "--add", "--cacheinfo",
             "160000," + "1" * 40 + ",submodule"], check=True,
        )
        with self.assertRaises(ValueError):
            self.snapshot()


if __name__ == "__main__":
    unittest.main()
