# /// script
# dependencies = ["requests"]
# ///
"""Tripo 图生 3D：把一张或几张参考图转成 GLB，带面数上限。

用法：uv run Tools/tripo/tripo_generate.py --face-limit 500 --out <输出目录> <图1.png> [图2.png ...]
输出：<输出目录>/<图名>.glb 和 <图名>.task.json。已经存在的 GLB 不会重新生成（不重复花额度）。

API key 不放在这个仓库里：从环境变量 TRIPO_API_KEY 读，没有就读 ~/Dev/web-ai/WildfireTwinLA/.env 里的那一行。
key 不会被打印。
"""

import argparse
import concurrent.futures as cf
import json
import os
import pathlib
import sys
import time

import requests

API = "https://api.tripo3d.ai/v2/openapi"
KEY_FALLBACK = pathlib.Path.home() / "Dev/web-ai/WildfireTwinLA/.env"


def load_key() -> str:
    key = os.environ.get("TRIPO_API_KEY")
    if not key and KEY_FALLBACK.exists():
        for line in KEY_FALLBACK.read_text().splitlines():
            if line.startswith("TRIPO_API_KEY="):
                key = line.split("=", 1)[1].strip().strip('"').strip("'")
    if not key:
        sys.exit("TRIPO_API_KEY not found")
    return key


S = requests.Session()
S.headers["Authorization"] = f"Bearer {load_key()}"


def call(method: str, path: str, **kw) -> dict:
    r = S.request(method, API + path, timeout=120, **kw)
    body = r.json()
    if r.status_code != 200 or body.get("code") != 0:
        raise RuntimeError(f"{method} {path}: HTTP {r.status_code} {body}")
    return body["data"]


def generate(img: pathlib.Path, out: pathlib.Path, face_limit: int) -> str:
    glb = out / f"{img.stem}.glb"
    if glb.exists():
        return f"{img.stem}: skip (exists)"
    with img.open("rb") as f:
        token = call("POST", "/upload", files={"file": (img.name, f, "image/png")})["image_token"]
    task = call(
        "POST",
        "/task",
        json={
            "type": "image_to_model",
            "file": {"type": "png", "file_token": token},
            "texture": True,
            "pbr": False,
            "face_limit": face_limit,
        },
    )["task_id"]
    t0 = time.time()
    while True:
        data = call("GET", f"/task/{task}")
        status = data["status"]
        if status == "success":
            break
        if status in ("failed", "cancelled", "banned", "expired", "unknown"):
            raise RuntimeError(f"{img.stem}: task {task} {status}")
        if time.time() - t0 > 900:
            raise RuntimeError(f"{img.stem}: task {task} timed out")
        time.sleep(5)
    o = data.get("output", {})
    url = o.get("model") or o.get("pbr_model") or o.get("base_model")
    if not url:
        raise RuntimeError(f"{img.stem}: no model url in output keys {list(o)}")
    glb.write_bytes(requests.get(url, timeout=300).content)
    (out / f"{img.stem}.task.json").write_text(json.dumps({"task_id": task, "status": status, "face_limit": face_limit, "output_keys": list(o)}, indent=2))
    return f"{img.stem}: ok {glb.stat().st_size // 1024} KB in {time.time() - t0:.0f}s"


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--face-limit", type=int, default=500)
    ap.add_argument("--out", required=True)
    ap.add_argument("images", nargs="+")
    a = ap.parse_args()
    out = pathlib.Path(a.out).expanduser()
    out.mkdir(parents=True, exist_ok=True)
    print("balance before:", call("GET", "/user/balance")["balance"], flush=True)
    with cf.ThreadPoolExecutor(max_workers=3) as pool:
        futs = {pool.submit(generate, pathlib.Path(p).expanduser(), out, a.face_limit): p for p in a.images}
        for fut in cf.as_completed(futs):
            try:
                print(fut.result(), flush=True)
            except Exception as e:  # noqa: BLE001
                print(f"{futs[fut]}: ERROR {e}", flush=True)
    print("balance after:", call("GET", "/user/balance")["balance"], flush=True)


if __name__ == "__main__":
    main()
