# -*- coding: utf-8 -*-
"""构建单文件格子地图编辑器：把素材 base64 + baseline JSON 注入模板。

产物：Tools/GridMapEditor.html —— 双击即用，离线、零依赖。
用法：python Tools/BuildGridMapEditor.py
"""
import os, io, json, base64, glob

ROOT = r"Y:/PixelAdventureTown"
ART = os.path.join(ROOT, "Assets", "Resources", "UI", "Art", "格子地图")
TPL = os.path.join(ROOT, "Tools", "GridMapEditor.template.html")
BASE = os.path.join(ROOT, "Assets", "Resources", "Config", "gridmap_edit_ch1.txt")
OUT = os.path.join(ROOT, "Tools", "GridMapEditor.html")

# 需要内嵌的素材
names = []
for pat in ["grid_tile_forest_grass_*.png", "grid_tile_forest_stone_*.png",
            "grid_tile_forest_bare_*.png", "grid_tile_forest_entry_*.png",
            "grid_tile_forest_bossgate_*.png", "grid_block_forest_*.png",
            "grid_fog_cloud.png",
            # 【2026-12-08 玩法标记】精英/Boss/宝箱笔刷缩略图 + 地图上画的图标
            "grid_icon_elite.png", "grid_icon_boss.png", "grid_icon_chest.png"]:
    names += [os.path.basename(p) for p in glob.glob(os.path.join(ART, pat))]
names = sorted(set(names))

img = {}
for n in names:
    with open(os.path.join(ART, n), "rb") as f:
        b64 = base64.b64encode(f.read()).decode("ascii")
    img[n] = "data:image/png;base64," + b64

with io.open(BASE, encoding="utf-8") as f:
    baseline_text = f.read().strip()
baseline = json.loads(baseline_text)
# 只要 cells/cols/rows，内嵌精简
embed_base = {"v": baseline["v"], "chapter": baseline["chapter"],
              "cols": baseline["cols"], "rows": baseline["rows"],
              "cells": baseline["cells"]}

tpl = io.open(TPL, encoding="utf-8").read()
html = tpl.replace("__IMG__", json.dumps(img, ensure_ascii=False))
html = html.replace("__BASE__", json.dumps(embed_base, ensure_ascii=False, separators=(",", ":")))

with io.open(OUT, "w", encoding="utf-8", newline="\n") as f:
    f.write(html)

print("构建完成:", OUT)
print("内嵌素材:", len(img), "张")
print("baseline 格数:", len(embed_base["cells"]))
print("产物大小:", round(os.path.getsize(OUT) / 1024 / 1024, 2), "MB")
