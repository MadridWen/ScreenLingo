"""Install the pinned RapidOCR ONNX conversion of PP-OCRv5 mobile."""
import argparse
from install_model import ROOT, install


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    directory = ROOT / "models" / "pp-ocrv5-mobile"
    base = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5"
    for stage, checksum in (
        ("det", "4d97c44a20d30a81aad087d6a396b08f786c4635742afc391f6621f5c6ae78ae"),
        ("rec", "5825fc7ebf84ae7a412be049820b4d86d77620f204a041697b0494669b1742c5"),
    ):
        install(directory, f"{base}/{stage}/", {f"ch_PP-OCRv5_{stage}_mobile.onnx": checksum}, args.verify_only)
