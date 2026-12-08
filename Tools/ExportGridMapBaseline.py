# -*- coding: utf-8 -*-
"""导出第一章格子地图「当前版」为可编辑 baseline（2026-12-08）。

数据源：.workbuddy/tmp-gridmap/_verify_v8.py 的精确复刻（主人已验收的 v9 预览同一套），
导出表现字段 groundKind/blockKind/gv/bv + 玩法标记 marker。

输出：Assets/Resources/Config/gridmap_edit_ch1.txt（纯 JSON，TextAsset 可 Resources.Load）
格式：{"v":3,"chapter":1,"cols":28,"rows":27,
        "cells":[ groundKind,blockKind,gv,bv,marker, ... ]}  # 拍平一维，行优先 row*cols+col

gv=地面变体 / bv=装饰变体（编辑器可逐格分别指定）。
baseline 里 gv/bv 写同一个确定性值：C# 两侧各自取模 → 表现与拆开前完全一致。
marker 对齐 GridCellKind：0=不改(保留程序生成) / 3=精英 / 4=Boss / 11=宝箱。
baseline 只给程序生成的 Boss 格写 4，让编辑器能看见它；其余格 0（玩家显式放置才写）。
C# 加载器发现 marker Boss 就在原位 → 不动任务链；挪走才同步 questIndices 末项。
可重复运行，完全覆盖。
"""
import json, os, io

ROOT = r"Y:/PixelAdventureTown"
TMP = os.path.join(ROOT, ".workbuddy", "tmp-gridmap")
OUT = os.path.join(ROOT, "Assets", "Resources", "Config", "gridmap_edit_ch1.txt")

# ── 复用 v8 复刻：ISLAND / pset / corridors / plaza_cells / keep / content / START / BOSS / COLS / ROWS
src = io.open(os.path.join(TMP, "_verify_v8.py"), encoding="utf-8").read()
g = {"__name__": "_baseline_export"}
exec(compile(src, "_verify_v8.py", "exec"), g)
COLS, ROWS = g["COLS"], g["ROWS"]
ISLAND, pset, corridors, plaza_cells, keep, content = (
    g["ISLAND"], g["pset"], g["corridors"], g["plaza_cells"], g["keep"], g["content"])
START, BOSS = g["START"], g["BOSS"]

# groundKind: 0 Grass / 1 Bare / 2 Stone / 3 BareEdge / 4 StoneEdge / 5 Entry / 6 BossGate / 7 Void
# blockKind : 0 None / 1 Tree / 2 Rock / 3 Water / 4 Cliff
GRASS, STONE, ENTRY, BOSSGATE, VOID = 0, 2, 5, 6, 7
NONE, TREE, ROCK, WATER, CLIFF = 0, 1, 2, 3, 4

road = pset | corridors
forest = ISLAND - keep

cells = []
for r in range(ROWS):
    for c in range(COLS):
        p = (c, r)
        if p not in ISLAND:
            cells.append([VOID, NONE, 0, 0, 0])
            continue
        # 地面
        if p == START:
            gk = ENTRY
        elif p == BOSS:
            gk = BOSSGATE
        elif p in road:
            gk = STONE
        else:
            gk = GRASS
        # 装饰：封死区按预览脚本的同款确定性规则撒树石水崖
        bk, var = NONE, (c * 7 + r * 3) % 6
        if p in forest:
            import random as _rnd
            rr = _rnd.Random(c * 131 + r * 17)
            v = rr.random()
            if v < 0.68:
                bk = TREE
            elif v < 0.83:
                bk = ROCK
            elif v < 0.92:
                bk = WATER
            else:
                bk = CLIFF
            var = (c * 3 + r * 5) % 8
        # gv/bv 同值写入：C# 地面侧 %6/%3/%5、装饰侧 %3/%2/%2 → 表现与拆开前一致
        # marker：只给原 Boss 格写 4（编辑器可见、加载器原位不动任务链），其余 0
        marker = 4 if p == BOSS else 0
        cells.append([gk, bk, var, var, marker])

# cells 拍平成一维 int[]（JsonUtility 不支持 jagged array）：[g,b,gv,bv,m, ...]
flat = [x for cell in cells for x in cell]
doc = {"v": 3, "chapter": 1, "cols": COLS, "rows": ROWS, "cells": flat}
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with io.open(OUT, "w", encoding="utf-8", newline="") as f:
    json.dump(doc, f, ensure_ascii=False, separators=(",", ":"))

# 自检
assert len(cells) == COLS * ROWS
from collections import Counter
gc = Counter(x[0] for x in cells)
bc = Counter(x[1] for x in cells)
mc = Counter(x[4] for x in cells)
print("导出:", OUT)
print("格数:", len(cells), "地面分布:", dict(gc), "装饰分布:", dict(bc), "标记:", dict(mc))
print("字节:", os.path.getsize(OUT))
