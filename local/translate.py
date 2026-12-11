"""Persistent, offline English to Simplified Chinese translation worker."""
import json
import ctypes
import os
import sys
import unicodedata
from functools import lru_cache
from pathlib import Path


def label_key(text):
    return " ".join(unicodedata.normalize("NFKC", text).casefold().split())


def country_labels():
    from babel import Locale

    english = Locale.parse("en").territories
    chinese = Locale.parse("zh_Hans").territories
    labels = {label_key(name): chinese[code] for code, name in english.items()
              if len(code) == 2 and code in chinese}
    # Windows OCR can read an initial capital I as lowercase l (India → lndia).
    # Accept only whole-label variants of established names.
    for name, translation in list(labels.items()):
        if name.startswith("i"):
            labels.setdefault("l" + name[1:], translation)
        if " " in name:
            labels.setdefault(name.replace(" ", ""), translation)
    for alias in ("UK", "U.K.", "U. K.", "the United Kingdom"):
        labels[label_key(alias)] = chinese["GB"]
    return labels


@lru_cache(maxsize=1)
def chinese_converter():
    from opencc import OpenCC
    return OpenCC("t2s")


def simplified_chinese(text):
    # M2M100 has a single Chinese language token and may produce traditional text.
    if not text:
        return text
    if os.name != "nt":
        return chinese_converter().convert(text)
    convert = ctypes.windll.kernel32.LCMapStringEx
    simplified = 0x02000000  # LCMAP_SIMPLIFIED_CHINESE
    length = convert("zh-CN", simplified, text, -1, None, 0, None, None, 0)
    if not length:
        raise ctypes.WinError()
    buffer = ctypes.create_unicode_buffer(length)
    if not convert("zh-CN", simplified, text, -1, buffer, length, None, None, 0):
        raise ctypes.WinError()
    return buffer.value


def translate_batch(texts, labels, translator, source, target, m2m):
    output = [labels.get(label_key(text)) for text in texts]
    pending = [index for index, value in enumerate(output) if value is None]
    if pending:
        source_token = "__en__" if m2m else ">>cmn_Hans<<"
        tokens = [[source_token, *source.encode(texts[i], out_type=str)[:510], "</s>"]
                  for i in pending]
        limit = min(384, max(24, 3 * max(map(len, tokens)) + 12))
        results = translator.translate_batch(tokens, target_prefix=[["__zh__"] for _ in tokens] if m2m else None,
                                             beam_size=3 if m2m else 4, max_batch_size=8, no_repeat_ngram_size=4,
                                             max_input_length=512, max_decoding_length=limit)
        for index, item in zip(pending, results, strict=True):
            pieces = item.hypotheses[0]
            output[index] = simplified_chinese(target.decode(pieces[1:])) if m2m else target.decode(pieces)
    return output


def main():
    import ctranslate2
    import sentencepiece

    models = Path(os.environ.get("SCREENLINGO_MODEL_DIR", Path(__file__).resolve().parents[1] / "models"))
    default = "m2m100-418m-int8" if (models / "m2m100-418m-int8" / "model.bin").is_file() else "opus-mt-en-zh-int8"
    name = os.environ.get("SCREENLINGO_LOCAL_MODEL", default)
    if name not in ("opus-mt-en-zh-int8", "m2m100-418m-int8"):
        raise ValueError("Unknown local translation model")
    directory = models / name
    m2m = name == "m2m100-418m-int8"
    translator = ctranslate2.Translator(str(directory), device="cpu",
                                        compute_type="int8", intra_threads=4)
    source = sentencepiece.SentencePieceProcessor(model_file=str(directory / ("sentencepiece.bpe.model" if m2m else "source.spm")))
    target = source if m2m else sentencepiece.SentencePieceProcessor(model_file=str(directory / "target.spm"))
    labels = country_labels()
    for line in sys.stdin:
        try:
            texts = json.loads(line)
            reply = {"texts": translate_batch(texts, labels, translator, source, target, m2m)}
        except Exception as exc:
            reply = {"error": str(exc)}
        print(json.dumps(reply, ensure_ascii=True), flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(json.dumps({"error": str(exc)}, ensure_ascii=True), flush=True)
        sys.exit(1)
