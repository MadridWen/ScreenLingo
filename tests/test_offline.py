"""Fast regression tests without model downloads, a desktop or API keys."""
import hashlib
import io
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

from local import install_model, translate
from portable import screenlingo


class Echo:
    def encode(self, text, out_type):
        return list(text)

    def decode(self, pieces):
        return "".join(pieces)

    def translate_batch(self, tokens, **options):
        if not all(len(row) <= options["max_input_length"] for row in tokens):
            raise AssertionError("input exceeds model budget")
        return [SimpleNamespace(hypotheses=[row[1:-1]]) for row in tokens]


class TranslationTests(unittest.TestCase):
    def test_offline_model_check(self):
        with tempfile.TemporaryDirectory() as root, patch.object(install_model, "urlopen") as network:
            folder = Path(root) / "missing"
            files = {"model.bin": hashlib.sha256(b"good").hexdigest()}
            with self.assertRaises(ValueError):
                install_model.install(folder, "", files, verify_only=True)
            self.assertFalse(folder.exists())
            folder.mkdir()
            model = folder / "model.bin"
            model.write_bytes(b"bad")
            with self.assertRaises(ValueError):
                install_model.install(folder, "", files, verify_only=True)
            self.assertEqual(model.read_bytes(), b"bad")
            model.write_bytes(b"good")
            install_model.install(folder, "", files, verify_only=True)
            network.assert_not_called()

    def test_model_repair_checks_before_replacing(self):
        with tempfile.TemporaryDirectory() as root, patch.object(install_model, "urlopen") as network:
            folder = Path(root)
            model = folder / "model.bin"
            model.write_bytes(b"original")
            files = {model.name: hashlib.sha256(b"good").hexdigest()}
            network.return_value = io.BytesIO(b"truncated")
            with self.assertRaisesRegex(ValueError, "SHA-256"):
                install_model.install(folder, "", files)
            self.assertEqual(model.read_bytes(), b"original")
            self.assertEqual(list(folder.iterdir()), [model])
            network.return_value = io.BytesIO(b"good")
            install_model.install(folder, "", files)
            self.assertEqual(model.read_bytes(), b"good")
            install_model.install(folder, "", files)
            self.assertEqual(network.call_count, 2)

    def test_decoding_modes(self):
        for m2m, default in [(True, 3), (False, 4)]:
            self.assertEqual(translate.beam_size("fast", m2m), 1)
            self.assertEqual(translate.beam_size("balanced", m2m), default)
            self.assertEqual(translate.beam_size("unknown", m2m), default)
            self.assertEqual(translate.beam_size("quality", m2m), 5)

    def test_token_boundaries_and_order(self):
        model = Echo()
        for size in (509, 510, 511, 600, 1500):
            original = "x" * (size - 3) + "END"
            result = translate.translate_batch(["Sign in", original, "Hello"], translate.WEB_LABELS,
                                               model, model, model, False)
            self.assertEqual(result, ["登录", original, "Hello"])

    def test_chunk_boundaries(self):
        pieces = ["abc"] * 250 + ["。"] + ["▁word"] * 600
        parts = list(translate.token_chunks(pieces))
        self.assertEqual(parts[0][-1], "。")
        self.assertTrue(parts[2][0].startswith("▁"))
        self.assertEqual(sum(parts, []), pieces)

    def test_sentences(self):
        self.assertEqual(list(translate.english_sentences("Mr. Li paid 3.5 dollars. He left.")),
                         ["Mr. Li paid 3.5 dollars.", "He left."])


class WorkerTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        (root / "local").mkdir()
        (root / "local/translate.py").write_text("""
import json, sys, time
for line in sys.stdin:
    data = json.loads(line)
    if data == ["sleep"]:
        time.sleep(20)
    if data == ["exit"]:
        sys.exit(1)
    print(json.dumps({"texts": [] if data == ["bad"] else data}), flush=True)
""", encoding="utf-8")
        self.enterContext(patch.object(screenlingo, "RESOURCES", root))
        self.enterContext(patch.object(screenlingo, "check_runtime", return_value=sys.executable))
        self.worker = screenlingo.TranslationWorker()
        self.addCleanup(self.worker.shutdown)

    def test_reuse_and_switch(self):
        self.assertEqual(self.worker.translate(["One"], "opus"), ["One"])
        original = self.worker.process
        self.assertEqual(self.worker.translate(["Two"], "opus"), ["Two"])
        self.assertIs(self.worker.process, original)
        self.worker.translate(["Three"], "m2m")
        self.assertIsNot(self.worker.process, original)
        self.assertIsNotNone(original.poll())
        self.worker.close()
        self.assertIsNone(self.worker.process)
        self.assertEqual(self.worker.translate(["Four"], "opus"), ["Four"])

    def test_crash_and_malformed_reply(self):
        for problem in ("exit", "bad"):
            with self.assertRaises(RuntimeError):
                self.worker.translate([problem], "opus")
            self.assertIsNone(self.worker.process)
            self.assertEqual(self.worker.translate(["Next"], "opus"), ["Next"])

    def test_timeout(self):
        with self.assertRaises(TimeoutError):
            self.worker.translate(["sleep"], "opus", timeout=0.1)
        self.assertIsNone(self.worker.process)
        self.assertEqual(self.worker.translate(["Next"], "opus"), ["Next"])
