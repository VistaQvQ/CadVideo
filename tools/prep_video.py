#!/usr/bin/env python3
"""CadVideo 视频预处理：把视频/图片序列转成 AutoCAD 插件可直接绘制的色块帧流 (.cvd)。

设计动机：AutoCAD 进程内不引入 ffmpeg/解码器依赖。预处理阶段完成
  解码 -> 降采样 -> 统一量化(固定调色板，避免帧间闪烁) -> 行程合并(RLE + 纵向合并)
输出紧凑的矩形色块帧，插件端只需把矩形拆成两个带真彩色的三角形提交给 WorldDraw.Geometry.Shell。

用法：
  python3 prep_video.py input.mp4 -o demo.cvd --cols 160 --rows 90 --fps 15
  python3 prep_video.py frames/%04d.png -o demo.cvd --cols 200 --rows 112 --colors 256
"""
from __future__ import annotations

import argparse
import json
import os
import struct
import subprocess
import sys
from dataclasses import dataclass

import numpy as np
from PIL import Image

MAGIC = b"CVD1"
VERSION = 1
# 文件布局（小端）：
#   head  = magic(4) ver(H) cols(H) rows(H) paletteN(H) fps(f) frameCount(I) indexOff(I)
#   table = frameCount * u64 帧数据偏移
#   frame = timestamp(f) blockCount(I) + blockCount * (x,y,w,h:u16, color:u8, pad:u8)
#   tail  = paletteN * (r,g,b:u8)


@dataclass
class Config:
    cols: int
    rows: int
    fps: float
    colors: int
    palette: str
    start: float
    duration: float | None
    max_frames: int | None


def run(cmd: list[str]) -> str:
    p = subprocess.run(cmd, capture_output=True, text=True)
    if p.returncode != 0:
        raise RuntimeError(f"command failed: {' '.join(cmd)}\n{p.stderr[-2000:]}")
    return p.stdout.strip()


def probe(path: str) -> tuple[float, float, int, int]:
    """返回 (fps, duration, width, height)。"""
    out = run([
        "ffprobe", "-v", "error", "-select_streams", "v:0",
        "-show_entries", "stream=r_frame_rate,avg_frame_rate,duration,width,height:format=duration",
        "-of", "json", path,
    ])
    info = json.loads(out)
    stream = info["streams"][0]
    def fps_of(v: str) -> float:
        try:
            a, b = v.split("/")
            return float(a) / float(b) if float(b) else 0.0
        except Exception:
            return 0.0
    fps = fps_of(stream.get("avg_frame_rate", "")) or fps_of(stream.get("r_frame_rate", "")) or 25.0
    dur = float(stream.get("duration") or info.get("format", {}).get("duration") or 0.0)
    return fps, dur, int(stream["width"]), int(stream["height"])


def make_palette(colors: int, mode: str) -> np.ndarray:
    """返回 (N,3) uint8 调色板。两种模式都保证跨帧固定，避免闪烁。"""
    if mode == "web216":
        levels = np.array([0, 51, 102, 153, 204, 255], dtype=np.uint8)
        pal = np.array([(r, g, b) for r in levels for g in levels for b in levels], dtype=np.uint8)
        if colors < 216:  # 均匀抽取
            pal = pal[np.linspace(0, len(pal) - 1, colors).astype(int)]
        return pal
    # cube: 按每通道量化级数均分，N 取 cube^k 最接近 colors 的 k
    best = min(range(2, 11), key=lambda k: abs(round(colors ** (1 / k)) ** k - colors))
    side = max(2, min(256, round(colors ** (1 / best))))
    pal = np.array([(r, g, b) for r in np.linspace(0, 255, side, dtype=np.uint8)
                    for g in np.linspace(0, 255, side, dtype=np.uint8)
                    for b in np.linspace(0, 255, side, dtype=np.uint8)], dtype=np.uint8)
    if len(pal) > colors:
        pal = pal[np.linspace(0, len(pal) - 1, colors).astype(int)]
    return pal


def quantize(rgb: np.ndarray, pal: np.ndarray) -> np.ndarray:
    """逐像素最近色调量。14400*256 量级用广播分块，避免一次性大内存。"""
    flat = rgb.reshape(-1, 3).astype(np.int16)
    out = np.empty(flat.shape[0], dtype=np.uint8)
    p = pal.astype(np.int16)
    for s in range(0, flat.shape[0], 4096):
        part = flat[s:s + 4096]
        d = ((part[:, None, :] - p[None, :, :]) ** 2).sum(axis=2)
        out[s:s + len(part)] = np.argmin(d, axis=1)
    return out


def merge_blocks(idx: np.ndarray) -> list[tuple[int, int, int, int, int]]:
    """把二维调色板索引合并成尽量少的 (x,y,w,h,color) 矩形色块。"""
    cols, rows = idx.shape[1], idx.shape[0]
    blocks: list[tuple[int, int, int, int, int]] = []
    # 逐行水平 RLE + 与上一行同 key 段纵向合并
    active: dict[tuple[int, int, int], tuple[int, int]] = {}
    for y in range(rows):
        row = idx[y]
        change = np.empty(cols, dtype=bool)
        change[0] = True
        change[1:] = row[1:] != row[:-1]
        edges = np.flatnonzero(change).tolist() + [cols]
        runs: list[tuple[int, int, int]] = []
        for i in range(len(edges) - 1):
            x, end = edges[i], edges[i + 1]
            color = int(row[x])
            if end - x >= 1:
                runs.append((x, end - x, color))
        seen: set[tuple[int, int, int]] = set()
        for x, w, color in runs:
            key = (x, w, color)
            seen.add(key)
            if key in active:
                y0, h = active[key]
                active[key] = (y0, h + 1)
            else:
                active[key] = (y, 1)
        for key in list(active):
            if key in seen:
                continue
            x, w, color = key
            y0, h = active.pop(key)
            blocks.append((x, y0, w, h, color))
    for key, (y0, h) in active.items():
        x, w, color = key
        blocks.append((x, y0, w, h, color))
    # 块数量过多时按面积降序，让大块先提交（Shell 面序即绘制序）
    blocks.sort(key=lambda b: -(b[2] * b[3]))
    return blocks


def iter_frames(cfg: Config, src: str):
    """产出 (timestamp, PIL.Image 缩放后) 。"""
    if os.path.isfile(src) or "://" in src:
        fps, dur, w, h = probe(src)
        vfps = cfg.fps
        cmd = ["ffmpeg", "-v", "error"]
        if cfg.start > 0:
            cmd += ["-ss", str(cfg.start)]
        cmd += ["-i", src]
        if cfg.duration:
            cmd += ["-t", str(cfg.duration)]
        cmd += ["-vf", f"fps={vfps}", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"]
        p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        truncated = False
        try:
            frame_bytes = w * h * 3
            i = 0
            while True:
                buf = p.stdout.read(frame_bytes)
                if len(buf) < frame_bytes:
                    break
                img = Image.frombytes("RGB", (w, h), buf)
                img = img.resize((cfg.cols, cfg.rows), Image.Resampling.BILINEAR)
                yield i / vfps, img
                i += 1
                if cfg.max_frames and i >= cfg.max_frames:
                    truncated = True
                    break
        finally:
            if truncated:
                p.terminate()
            p.stdout.close()
            p.wait()
            err = p.stderr.read().decode(errors="replace")
            if not truncated and p.returncode != 0 and err:
                print("ffmpeg:", err[-500:], file=sys.stderr)
    else:
        import glob
        paths = sorted(glob.glob(src))
        for i, path in enumerate(paths):
            with Image.open(path) as im:
                img = im.convert("RGB").resize((cfg.cols, cfg.rows), Image.Resampling.BILINEAR)
            yield i / cfg.fps, img
            if cfg.max_frames and i + 1 >= cfg.max_frames:
                break


def write_cvd(path: str, cfg: Config, frames: list[tuple[float, list[tuple[int, int, int, int, int]]]], pal: np.ndarray):
    tmp = path + ".tmp"
    with open(tmp, "wb") as f:
        # 头: magic(4) ver(H) cols(H) rows(H) paletteN(H) fps(f) frameCount(I) indexOff(I) reserved(8)
        f.write(struct.pack("<4sHHHHfII", MAGIC, VERSION, cfg.cols, cfg.rows, len(pal), cfg.fps, len(frames), 0))
        index_off = f.tell()
        f.seek(index_off + 8 * len(frames), os.SEEK_SET)
        offsets: list[int] = []
        for t, blocks in frames:
            offsets.append(f.tell())
            f.write(struct.pack("<fI", t, len(blocks)))
            for x, y, w, h, c in blocks:
                f.write(struct.pack("<HHHHBB", x, y, w, h, c, 0))
        end = f.tell()
        f.seek(index_off)
        for off in offsets:
            f.write(struct.pack("<Q", off))
        f.seek(20)  # 回写头部的 indexOff 字段
        f.write(struct.pack("<I", index_off))
        f.seek(end)
        f.write(pal.astype(np.uint8).tobytes())
    os.replace(tmp, path)


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("input", help="视频文件或图片序列 glob（用引号包住）")
    ap.add_argument("-o", "--output", default="video.cvd", help="输出 .cvd 文件")
    ap.add_argument("--cols", type=int, default=160, help="网格列数（默认160，宽1600 => 每格10）")
    ap.add_argument("--rows", type=int, default=90, help="网格行数（默认90，高900 => 每格10）")
    ap.add_argument("--fps", type=float, default=0.0, help="输出帧率，0=沿用视频帧率（图片序列默认15）")
    ap.add_argument("--colors", type=int, default=256, help="调色板颜色数 8..256")
    ap.add_argument("--palette", choices=("cube", "web216"), default="cube")
    ap.add_argument("--start", type=float, default=0.0)
    ap.add_argument("--duration", type=float, default=0.0)
    ap.add_argument("--max-frames", type=int, default=0)
    a = ap.parse_args()
    fps = a.fps
    if fps <= 0:
        if os.path.isfile(a.input) or "://" in a.input:
            try:
                fps = probe(a.input)[0]
            except Exception:
                fps = 15.0
        else:
            fps = 15.0
    cfg = Config(a.cols, a.rows, fps, max(8, min(256, a.colors)), a.palette,
                 a.start, a.duration or None, a.max_frames or None)
    pal = make_palette(cfg.colors, cfg.palette)
    frames: list[tuple[float, list[tuple[int, int, int, int, int]]]] = []
    n = 0
    for t, img in iter_frames(cfg, a.input):
        rgb = np.asarray(img, dtype=np.uint8)
        idx = quantize(rgb, pal).reshape(cfg.rows, cfg.cols)
        blocks = merge_blocks(idx)
        frames.append((round(t, 4), blocks))
        n += 1
        if n % 30 == 0:
            print(f"  {n} frames, blocks/frame avg={sum(len(b) for _, b in frames) / n:.0f}", file=sys.stderr)
    if not frames:
        print("no frames decoded", file=sys.stderr)
        return 1
    write_cvd(a.output, cfg, frames, pal)
    size = os.path.getsize(a.output)
    meta = {
        "file": os.path.abspath(a.output), "source": a.input, "cols": cfg.cols, "rows": cfg.rows,
        "fps": cfg.fps, "frames": len(frames), "palette": len(pal), "paletteMode": cfg.palette,
        "seconds": frames[-1][0], "bytes": size,
        "blocksAvg": round(sum(len(b) for _, b in frames) / len(frames), 1),
        "blocksMax": max(len(b) for _, b in frames),
    }
    with open(a.output + ".json", "w", encoding="utf-8") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)
    print(json.dumps(meta, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
