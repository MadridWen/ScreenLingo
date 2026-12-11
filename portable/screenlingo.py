"""On-demand region OCR and offline translation for macOS and Linux."""
import argparse
import json
import os
from pathlib import Path
import queue
import shutil
import subprocess
import sys
import tempfile
import threading


MAC = sys.platform == "darwin"
RESOURCES = Path(getattr(sys, "_MEIPASS", Path(__file__).resolve().parents[1]))
DATA = ((Path.home() / "Library/Application Support") if MAC else
        Path(os.environ.get("XDG_DATA_HOME") or Path.home() / ".local/share")) / "ScreenLingo"
MODELS = {"OPUS-MT": "opus-mt-en-zh-int8", "M2M100": "m2m100-418m-int8"}


def external_env():
    env = os.environ.copy()
    # External tools must load their system libraries outside the frozen GUI.
    if getattr(sys, "frozen", False) and not MAC:
        original = env.pop("LD_LIBRARY_PATH_ORIG", None)
        env.pop("LD_LIBRARY_PATH", None)
        if original:
            env["LD_LIBRARY_PATH"] = original
    env.pop("PYTHONHOME", None)
    env.pop("PYTHONPATH", None)
    return env


def run_tool(command, *, timeout=120, **kwargs):
    result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8",
                            errors="replace", env=external_env(), timeout=timeout, **kwargs)
    if result.returncode:
        raise RuntimeError(result.stderr.strip() or f"{Path(command[0]).name} 未成功完成")
    return result.stdout


def capture_region(image):
    if MAC:
        command = ["/usr/sbin/screencapture", "-i", "-s", "-x", str(image)]
    elif os.environ.get("XDG_SESSION_TYPE") == "wayland" or os.environ.get("WAYLAND_DISPLAY"):
        if not (shutil.which("grim") and shutil.which("slurp")):
            raise RuntimeError("Wayland 截图需要支持 grim 的合成器，并安装 grim 和 slurp。也可登录 X11 会话。")
        selection = subprocess.run(["slurp"], capture_output=True, text=True, env=external_env())
        if selection.returncode or not selection.stdout.strip():
            if selection.stderr.strip() and "cancel" not in selection.stderr.lower():
                raise RuntimeError(selection.stderr.strip())
            return False
        command = ["grim", "-g", selection.stdout.strip(), str(image)]
    else:
        if not shutil.which("scrot"):
            raise RuntimeError("请安装 scrot 以使用 X11 选区截图。")
        command = ["scrot", "-s", str(image)]
    result = subprocess.run(command, capture_output=True, text=True, env=external_env())
    if image.is_file() and image.stat().st_size and result.returncode == 0:
        return True
    detail = result.stderr.strip()
    if detail and not any(word in detail.lower() for word in ("cancel", "aborted")):
        raise RuntimeError(detail)
    return False


def read_image(image):
    if MAC:
        lines = json.loads(run_tool([str(RESOURCES / "vision-ocr"), str(image)]))
    else:
        if not shutil.which("tesseract"):
            raise RuntimeError("请安装 tesseract-ocr 和英文语言包 tesseract-ocr-eng。")
        lines = run_tool(["tesseract", str(image), "stdout", "-l", "eng", "--psm", "6"]).splitlines()
    return [line.strip() for line in lines if line.strip()]


def check_runtime(model):
    python = DATA / ".venv/bin/python"
    if not python.is_file() or not (DATA / "models" / model / "model.bin").is_file():
        choice = "opus" if model == MODELS["OPUS-MT"] else "m2m100"
        raise RuntimeError(f"请在解压目录运行 sh setup-local.sh {choice}，再重试。")
    return python


def translate(lines, model):
    python = check_runtime(model)
    env = external_env()
    env.update(SCREENLINGO_MODEL_DIR=str(DATA / "models"), SCREENLINGO_LOCAL_MODEL=model,
               PYTHONIOENCODING="utf-8")
    worker = subprocess.run([str(python), str(RESOURCES / "local/translate.py")],
                            input=json.dumps(lines) + "\n", capture_output=True,
                            encoding="utf-8", env=env, timeout=180)
    if not worker.stdout.strip():
        raise RuntimeError(worker.stderr.strip() or "翻译进程未返回结果")
    reply = json.loads(worker.stdout)
    if worker.returncode or "error" in reply:
        raise RuntimeError(reply.get("error") or worker.stderr)
    return reply["texts"]


def translate_image(image, model):
    lines = read_image(image)
    if not lines:
        raise ValueError("选区内未识别到英文，请重新框选。")
    return {"source": lines, "translation": translate(lines, model)}


def desktop():
    import tkinter as tk
    from tkinter import ttk
    from tkinter.scrolledtext import ScrolledText

    root = tk.Tk()
    root.title("ScreenLingo · 屏译")
    root.geometry("650x470")
    root.minsize(420, 320)
    content = ttk.Frame(root, padding=16)
    content.pack(fill="both", expand=True)
    toolbar = ttk.Frame(content)
    toolbar.pack(fill="x")
    ttk.Label(toolbar, text="本地模型").pack(side="left")
    selected = tk.StringVar(value="M2M100" if (DATA / "models" / MODELS["M2M100"] / "model.bin").exists() else "OPUS-MT")
    chooser = ttk.Combobox(toolbar, textvariable=selected, values=list(MODELS), width=10, state="readonly")
    chooser.pack(side="left", padx=8)
    button = ttk.Button(toolbar, text="框选并翻译")
    button.pack(side="right")
    status = tk.StringVar(value="拖动框选英文内容，按 Esc 可取消。")
    ttk.Label(content, textvariable=status, wraplength=570).pack(anchor="w", pady=(10, 0))
    views = []
    for title in ("识别原文", "简体中文"):
        ttk.Label(content, text=title).pack(anchor="w", pady=(12, 4))
        view = ScrolledText(content, wrap="word", height=5, state="disabled")
        view.pack(fill="both", expand=True)
        views.append(view)
    events = queue.Queue()

    def work(model):
        try:
            with tempfile.TemporaryDirectory(prefix="screenlingo-") as folder:
                image = Path(folder) / "region.png"
                if not capture_region(image):
                    events.put(("done", "已取消框选。"))
                    return
                events.put(("captured", None))
                events.put(("result", translate_image(image, model)))
        except Exception as exc:
            events.put(("done", str(exc)))

    def poll():
        try:
            event, data = events.get_nowait()
        except queue.Empty:
            root.after(100, poll)
            return
        root.deiconify()
        if event == "captured":
            status.set("正在识别并翻译…")
            root.after(100, poll)
            return
        if event == "result":
            for view, lines in zip(views, (data["source"], data["translation"])):
                view.configure(state="normal")
                view.delete("1.0", "end")
                view.insert("1.0", "\n".join(lines))
                view.configure(state="disabled")
            status.set("翻译完成。可选中文字复制。")
        else:
            status.set(data)
        button.configure(state="normal")
        chooser.configure(state="readonly")

    def start():
        model = MODELS[selected.get()]
        try:
            check_runtime(model)
        except RuntimeError as exc:
            status.set(str(exc))
            return
        button.configure(state="disabled")
        chooser.configure(state="disabled")
        root.withdraw()
        root.after(250, lambda: threading.Thread(target=work, args=(model,), daemon=True).start())
        root.after(300, poll)

    button.configure(command=start)
    root.mainloop()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--translate-image", type=Path)
    parser.add_argument("--model", choices=MODELS, default="OPUS-MT")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.translate_image:
        result = json.dumps(translate_image(args.translate_image, MODELS[args.model]), ensure_ascii=False)
        if args.output:
            args.output.write_text(result, encoding="utf-8")
        else:
            print(result)
    else:
        desktop()
