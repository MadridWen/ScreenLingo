"""Persistent offline translation worker for M2M100 and English–Chinese OPUS-MT."""
import json
import ctypes
import os
import re
import sys
import unicodedata
from functools import lru_cache
from pathlib import Path


def label_key(text):
    return " ".join(unicodedata.normalize("NFKC", text).casefold().split())


# Whole controls and publication names have little context for a sentence model.
WEB_LABELS = {
    "bbc": "BBC", "ap": "AP", "cnn": "CNN", "u.s.": "美国",
    "world": "国际", "politics": "政治", "sports": "体育", "entertainment": "娱乐",
    "business": "商业", "science": "科学", "newsletters": "新闻简报", "quizzes": "测验",
    "more": "更多", "sign in": "登录", "signin": "登录", "log in": "登录",
    "sign up": "注册", "subscribe": "订阅", "donate": "捐款", "stock market": "股市",
    "privacy policy": "隐私政策", "cookie policy": "Cookie 政策", "privacy choices": "隐私选项",
    "we care about your privacy": "我们重视您的隐私", "accept all": "全部接受",
    "i accept all": "全部接受", "reject all": "全部拒绝", "i reject all": "全部拒绝",
    "i reject all (except strictly necessary)": "仅允许必要项",
    "reject all (except strictly necessary)": "仅允许必要项",
    "manage preferences": "管理偏好设置", "save preferences": "保存偏好设置",
    "see purposes and manage privacy choices": "查看用途并管理隐私选项",
}


def lookup_label(text, labels):
    key = label_key(text)
    if key in labels:
        return labels[key]
    # OCR sometimes includes the dropdown chevron in a menu label.
    if key.endswith(("√", "∨", "⌄", "▾", "▼", " ▸")):
        return labels.get(key[:-1].rstrip())
    if key.endswith("v") and text.strip()[:-1].rstrip().isupper():
        menu = key[:-1].rstrip()
        if menu in ("world", "u.s.", "politics", "sports", "entertainment", "business", "science", "more"):
            return labels.get(menu)
    return None


def english_sentences(text):
    # Recovered paragraphs may contain several sentences. Keep initials, titles
    # and decimal points together when feeding the sentence translation model.
    start = 0
    for boundary in re.finditer(r'(?<=[.!?])\s+(?=[A-Z])', text):
        end = boundary.start()
        if re.search(r'(?:\b[A-Za-z]|\b(?:Mr|Mrs|Ms|Dr|Prof|St|Jr|Sr|No|Inc|Ltd|vs|etc))\.$',
                     text[start:end], re.IGNORECASE):
            continue
        yield text[start:end]
        start = boundary.end()
    yield text[start:]


def chinese_punctuation(text):
    marks = {",": "，", ":": "：", ";": "；", "!": "！", "?": "？"}
    return re.sub(r'(?<=[\u3400-\u9fff])[,;:!?]', lambda match: marks[match[0]], text)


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


@lru_cache(maxsize=2)
def chinese_converter(traditional):
    from opencc import OpenCC
    return OpenCC("s2t" if traditional else "t2s")


def chinese_script(text, traditional):
    # M2M100 uses a single target token for both Chinese scripts.
    if not text:
        return text
    if os.name != "nt":
        return chinese_converter(traditional).convert(text)
    convert = ctypes.windll.kernel32.LCMapStringEx
    flag = 0x04000000 if traditional else 0x02000000
    locale = "zh-TW" if traditional else "zh-CN"
    length = convert(locale, flag, text, -1, None, 0, None, None, 0)
    if not length:
        raise ctypes.WinError()
    buffer = ctypes.create_unicode_buffer(length)
    if not convert(locale, flag, text, -1, buffer, length, None, None, 0):
        raise ctypes.WinError()
    return buffer.value


def token_chunks(pieces):
    """Reserve two model tokens. Prefer punctuation and SentencePiece word boundaries."""
    start = 0
    while len(pieces) - start > 510:
        end = start + 320
        for i in range(end, start + 159, -1):
            if pieces[i - 1].endswith((".", "!", "?", ",", ";", "。", "！", "？", "、", "，", "；")):
                end = i
                break
        else:
            end = next((i for i in range(end, start + 159, -1) if pieces[i].startswith("▁")), end)
        yield pieces[start:end]
        start = end
    yield pieces[start:]


def beam_size(mode, m2m):
    # Preserve the original search width for existing and portable installs.
    return {"fast": 1, "balanced": 3 if m2m else 4, "quality": 5}.get(mode, 3 if m2m else 4)


def translate_batch(texts, labels, translator, source, target, m2m, source_lang="EN", target_lang="ZH-HANS",
                    mode="balanced"):
    output = [lookup_label(text, labels) for text in texts]
    pending = [index for index, value in enumerate(output) if value is None]
    if pending:
        source_token = f"__{source_lang.split('-')[0].lower()}__" if m2m else ">>cmn_Hans<<"
        target_token = f"__{target_lang.split('-')[0].lower()}__"
        english_to_chinese = source_lang == "EN" and target_token == "__zh__"
        chunks = [(i, part) for i in pending
                  for sentence in (english_sentences(texts[i]) if english_to_chinese else [texts[i]])
                  for part in token_chunks(source.encode(sentence, out_type=str))]
        tokens = [[source_token, *part, "</s>"] for _, part in chunks]
        limit = min(384, max(24, 3 * max(map(len, tokens)) + 12))
        results = translator.translate_batch(tokens, target_prefix=[[target_token] for _ in tokens] if m2m else None,
                                             beam_size=beam_size(mode, m2m), max_batch_size=8, no_repeat_ngram_size=4,
                                             max_input_length=512, max_decoding_length=limit)
        for (index, _), item in zip(chunks, results, strict=True):
            pieces = item.hypotheses[0]
            text = target.decode(pieces[1:] if m2m else pieces)
            if m2m and target_token == "__zh__":
                text = chinese_script(text, target_lang == "ZH-HANT")
            if not text.strip():
                raise ValueError("Empty translation for a text segment")
            joiner = " " if output[index] and target_token not in ("__zh__", "__ja__") else ""
            output[index] = (output[index] or "") + joiner + (chinese_punctuation(text) if english_to_chinese else text)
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
    source_lang = os.environ.get("SCREENLINGO_SOURCE_LANGUAGE", "EN")
    target_lang = os.environ.get("SCREENLINGO_TARGET_LANGUAGE", "ZH-HANS")
    mode = os.environ.get("SCREENLINGO_TRANSLATION_MODE", "balanced")
    english_to_simplified = (source_lang, target_lang) == ("EN", "ZH-HANS")
    if not m2m and not english_to_simplified:
        raise ValueError("This OPUS-MT model supports only English to Simplified Chinese.")
    translator = ctranslate2.Translator(str(directory), device="cpu",
                                        compute_type="int8", intra_threads=4)
    source = sentencepiece.SentencePieceProcessor(model_file=str(directory / ("sentencepiece.bpe.model" if m2m else "source.spm")))
    target = source if m2m else sentencepiece.SentencePieceProcessor(model_file=str(directory / "target.spm"))
    labels = {**country_labels(), **WEB_LABELS} if english_to_simplified else {}
    for line in sys.stdin:
        try:
            texts = json.loads(line)
            reply = {"texts": translate_batch(texts, labels, translator, source, target, m2m, source_lang, target_lang, mode)}
        except Exception as exc:
            reply = {"error": str(exc)}
        print(json.dumps(reply, ensure_ascii=True), flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(json.dumps({"error": str(exc)}, ensure_ascii=True), flush=True)
        sys.exit(1)
