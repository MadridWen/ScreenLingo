"""Recognize text in a local image with the installed PP-OCRv5 mobile CPU models."""
import argparse
import json
import struct
import sys
from pathlib import Path


MODEL_DIR = Path(__file__).resolve().parents[1] / "models" / "pp-ocrv5-mobile"


def load_engine():
    from rapidocr import ModelType, OCRVersion, RapidOCR

    params = {
        "Global.use_cls": False,  # Screen text is normally upright.
        "Global.log_level": "warning",
        "EngineConfig.onnxruntime.intra_op_num_threads": 2,
        "EngineConfig.onnxruntime.inter_op_num_threads": 1,
        "EngineConfig.onnxruntime.enable_cpu_mem_arena": True,
        "Det.limit_type": "max",
        # Keep 1080p browser text at its native resolution for detection.
        "Det.limit_side_len": 2048,
        "Rec.rec_batch_num": 1,
    }
    for stage in ("Det", "Rec"):
        path = MODEL_DIR / f"ch_PP-OCRv5_{stage.lower()}_mobile.onnx"
        if not path.is_file():
            raise FileNotFoundError(f"Missing {path.name}. Run local/install_ocr.py first.")
        params[f"{stage}.ocr_version"] = OCRVersion.PPOCRV5
        params[f"{stage}.model_type"] = ModelType.MOBILE
        params[f"{stage}.model_path"] = str(path)
    return RapidOCR(params=params)


def bounds(points):
    xs, ys = zip(*points)
    return [int(min(xs)), int(min(ys)), int(max(xs)) + 1, int(max(ys)) + 1]


def read_lines(engine, image):
    result = engine(image, return_word_box=True, return_single_char_box=True)
    if not result.txts:
        return []
    lines = []
    for text, score, box, words in zip(result.txts, result.scores, result.boxes, result.word_results, strict=True):
        parts = [{"text": word, "bounds": bounds(points)} for word, _, points in words if word and points is not None]
        lines.append({"text": text, "score": float(score), "bounds": bounds(box), "parts": parts})
    return lines


def recognize(engine, image):
    import cv2

    if isinstance(image, Path):
        image = engine.load_img(image)
    lines = read_lines(engine, image)
    # Re-read small, uncertain Latin body text at 2x. One crop includes nearby
    # rows in the same column. Limit the extra CPU work on a busy desktop.
    pending = []
    for index, line in enumerate(lines):
        x, y, right, bottom = line["bounds"]
        text = line["text"]
        if (line["score"] < 0.96 and bottom-y <= 25 and text.count(" ") >= 4
                and sum(c.isascii() and c.isalpha() for c in text) >= 28
                and right-x <= min(960, len(text)*9)):
            pending.append(index)
    pending.sort(key=lambda i: lines[i]["score"])
    for _ in range(4):
        if not pending:
            break
        x, y, right, bottom = lines[pending[0]]["bounds"]
        left, top = max(0, x-20), max(0, y-48)
        patch = image[top:bottom+48, left:right+20]
        if not patch.size:
            break
        zoom = cv2.resize(patch, None, fx=2, fy=2, interpolation=cv2.INTER_CUBIC)
        candidates = read_lines(engine, zoom)
        for candidate in candidates:
            for item in [candidate, *candidate["parts"]]:
                x1, y1, x2, y2 = item["bounds"]
                item["bounds"] = [left+x1//2, top+y1//2, left+(x2+1)//2, top+(y2+1)//2]
        remaining = []
        for index in pending:
            original = lines[index]
            a, b, c, d = original["bounds"]
            if a < left or b < top or c > left+patch.shape[1] or d > top+patch.shape[0]:
                remaining.append(index)
                continue
            for candidate in candidates:
                u, v, w, z = candidate["bounds"]
                if (abs((v+z)-(b+d)) <= max(6, (d-b)*0.6)
                        and min(c,w)-max(a,u) >= 0.90*max(c-a,w-u)
                        and candidate["score"] >= lines[index]["score"]+0.02):
                    lines[index] = candidate
        pending = remaining
    return lines


def run_worker():
    # Frames arrive as little-endian width/height followed by packed BGRA pixels.
    reader = sys.stdin.buffer
    engine = None
    while header := reader.read(8):
        width, height = struct.unpack("<II", header)
        if not width or not height or width * height > 64 * 1024 * 1024:
            raise ValueError("Invalid frame dimensions")
        size = 4 * width * height
        pixels = reader.read(size)
        if len(pixels) != size:
            raise EOFError("Incomplete screen frame")
        if engine is None:
            import cv2
            import numpy as np
            engine = load_engine()
        bgra = np.frombuffer(pixels, dtype=np.uint8).reshape(height, width, 4)
        lines = recognize(engine, cv2.cvtColor(bgra, cv2.COLOR_BGRA2BGR))
        print(json.dumps({"lines": lines}, separators=(",", ":")), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image", type=Path, nargs="?")
    parser.add_argument("--worker", action="store_true")
    args = parser.parse_args()
    if args.worker:
        try:
            run_worker()
        except Exception as exc:
            print(json.dumps({"error": str(exc)}), flush=True)
            sys.exit(1)
    elif args.image:
        for line in recognize(load_engine(), args.image):
            print(line["text"])
    else:
        parser.error("provide an image file or use --worker")
