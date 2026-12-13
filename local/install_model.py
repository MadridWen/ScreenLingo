"""Install the pinned CPU translation model in the project directory."""
import argparse
import hashlib
import os
from pathlib import Path
import tempfile
from urllib.request import urlopen


ROOT = Path(__file__).resolve().parents[1]
OPUS_URL = ("https://huggingface.co/Zoowr/opus-mt-en-zh-ct2-int8/resolve/"
        "ab1bacf09e2b2666025328d0dbf109503df2cf95/")
OPUS_FILES = {
    "config.json": "72901fbd8abd89fb5cf4a388f26fc681f5c4c58a1e1a88b30b879f107270e7ee",
    "model.bin": "327584c20bb83c7e89d595bcfa30b6ef3771c10816f707e892c4bbb1f808a8fb",
    "shared_vocabulary.json": "4821251fdc0a6c9e889837b42427a90cb3240f71aef89681a5a6de525182a634",
    "source.spm": "5775ddc9e3ff2fae91554da56468ad35ff56edaba870fea74447bc7234bfdaa8",
    "target.spm": "81dc94efa84e4025ef38d25d5d07429fe41e3eb29d44003f1db6fe98487b0052",
    "vocab.json": "f1832ca38f7aa158b9a944ff583e4901e6b37d9d4ad9241f03838e636e9cfb03",
    "LICENSE": "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30",
}
M2M_URL = ("https://huggingface.co/mydubber-org/m2m100-418M-ct2-int8/resolve/"
           "71ff251591f41fa743595db5577a144460d77296/")
M2M_FILES = {
    "config.json": "72901fbd8abd89fb5cf4a388f26fc681f5c4c58a1e1a88b30b879f107270e7ee",
    "model.bin": "590e9c7e229e84de8affe7b15487660a286d3d76e44a4ca10e33099b198d9a76",
    "sentencepiece.bpe.model": "d8f7c76ed2a5e0822be39f0a4f95a55eb19c78f4593ce609e2edbc2aea4d380a",
    "shared_vocabulary.json": "18916ac68f9ac8fbd5250ca603dcb3861aac8672924d93a8dadc82eb3147f941",
    "LICENSE": "52412d7bc7ce4157ea628bbaacb8829e0a9cb3c58f57f99176126bc8cf2bfc85",
}


def install(model_dir, base, files, verify_only=False):
    if not verify_only:
        model_dir.mkdir(parents=True, exist_ok=True)
    for name, expected in files.items():
        path = model_dir / name
        if path.exists():
            with path.open("rb") as stream:
                if hashlib.file_digest(stream, "sha256").hexdigest() == expected:
                    continue
        if verify_only:
            raise ValueError(f"Missing or corrupt file: {name}")
        print(f"Downloading {name}", flush=True)
        temp = None
        try:
            with tempfile.NamedTemporaryFile(dir=model_dir, delete=False) as output:
                temp = Path(output.name)
                checksum = hashlib.sha256()
                with urlopen(base + name, timeout=120) as response:
                    received = 0
                    while chunk := response.read(1024 * 1024):
                        output.write(chunk)
                        checksum.update(chunk)
                        received += len(chunk)
                        if received % (8 * 1024 * 1024) == 0:
                            print(f"{name}: {received // (1024 * 1024)} MiB", flush=True)
            if checksum.hexdigest() != expected:
                raise ValueError(f"SHA-256 mismatch: {name}")
            os.replace(temp, path)
        finally:
            if temp:
                temp.unlink(missing_ok=True)
    print(f"Verified {len(files)} files: {model_dir}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", choices=("opus", "m2m100", "all"), default="all")
    parser.add_argument("--directory", type=Path, default=ROOT / "models")
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    if args.model in ("opus", "all"):
        install(args.directory / "opus-mt-en-zh-int8", OPUS_URL, OPUS_FILES, args.verify_only)
    if args.model in ("m2m100", "all"):
        install(args.directory / "m2m100-418m-int8", M2M_URL, M2M_FILES, args.verify_only)
