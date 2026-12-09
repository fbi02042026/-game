#!/usr/bin/env python3
"""
T1: 从 Battle.unity 抽取战斗世界（WorldRoot 整树 + Main Camera）生成 AdventureBattleWorld.prefab
只读源文件，不修改 Battle.unity。生成 prefab + .meta。
关键：只 remap 场景内定义的 fileID；外部 guid 引用（m_SourcePrefab/m_CorrespondingSourceObject 等）不动。
"""
import re, os, uuid

SCENE = r"Y:/PixelAdventureTown/Assets/Scenes/Battle.unity"
OUT_PREFAB = r"Y:/PixelAdventureTown/Assets/Resources/Prefabs/Battle/AdventureBattleWorld.prefab"
OUT_META = OUT_PREFAB + ".meta"

# --- 1. 读取场景文件，按 --- !u! 分块 ---
with open(SCENE, "r", encoding="utf-8") as f:
    raw = f.read()

blocks_raw = re.split(r'(?=^--- !u!)', raw, flags=re.MULTILINE)
blocks = []
block_map = {}  # file_id -> (class_id, block_text)
for b in blocks_raw:
    b = b.strip()
    if not b:
        continue
    m = re.match(r'--- !u!(\d+) &(\d+)', b)
    if not m:
        continue
    class_id = int(m.group(1))
    file_id = int(m.group(2))
    blocks.append((class_id, file_id, b))
    block_map[file_id] = (class_id, b)

print(f"Scene blocks: {len(blocks)}")

# --- 2. 确定要抽取的起始 fileID ---
SEED_FIDS = {1294751267, 1261208379}  # WorldRoot Transform + Main Camera Transform

# --- 3. BFS: 只收集场景内定义的 fileID（block_map 中存在的）---
needed_fids = set()
queue = list(SEED_FIDS)
visited = set()
while queue:
    fid = queue.pop()
    if fid in visited:
        continue
    visited.add(fid)
    if fid not in block_map:
        continue  # 外部引用，跳过
    needed_fids.add(fid)
    cid, b = block_map[fid]
    # 找所有 fileID: <N> 引用，只跟进场景内定义的
    for m2 in re.finditer(r'fileID:\s*(\d+)', b):
        ref = int(m2.group(1))
        if ref != 0 and ref not in visited:
            queue.append(ref)

print(f"Needed fileIDs (scene-internal): {len(needed_fids)}")

# --- 4. 分配新 fileID ---
fid_map = {}
new_id = 100000
for old_fid in sorted(needed_fids):
    fid_map[old_fid] = new_id
    new_id += 1

# --- 5. 重写 block 内容中的 fileID 引用 ---
# 只 remap fid_map 中的 fileID；其他 fileID（外部引用）保持原样
def remap_block(text, fid_map):
    def replacer(m):
        val = int(m.group(1))
        if val in fid_map:
            return f"fileID: {fid_map[val]}"
        return m.group(0)  # 外部引用不动
    return re.sub(r'fileID:\s*(\d+)', replacer, text)

# --- 6. 生成 prefab YAML ---
prefab_header = "%YAML 1.1\n%TAG !u! tag:yousandi.cn,2023:\n"

output_blocks = []
for cid, fid, b in blocks:
    if fid in needed_fids:
        new_b = remap_block(b, fid_map)
        new_b = re.sub(
            r'^--- !u!(\d+) &(\d+)',
            f'--- !u!\\1 &{fid_map[fid]}',
            new_b
        )
        output_blocks.append(new_b)

output_blocks.sort(key=lambda x: int(re.search(r'&(\d+)', x).group(1)))

prefab_content = prefab_header + "\n".join(output_blocks) + "\n"

# --- 7. 写入 prefab ---
os.makedirs(os.path.dirname(OUT_PREFAB), exist_ok=True)
with open(OUT_PREFAB, "w", encoding="utf-8") as f:
    f.write(prefab_content)
print(f"Written: {OUT_PREFAB} ({len(prefab_content)} bytes)")

# --- 8. 生成 .meta ---
new_guid = uuid.uuid4().hex
meta_content = f"""fileFormatVersion: 2
guid: {new_guid}
PrefabImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
with open(OUT_META, "w", encoding="utf-8") as f:
    f.write(meta_content)
print(f"Written: {OUT_META} (guid: {new_guid})")

# --- 9. 验证 ---
print(f"\n--- 验证 ---")
print(f"输出块数: {len(output_blocks)}")

# 检查重复 fileID
all_ids = []
for b in output_blocks:
    m = re.search(r'&(\d+)', b)
    if m:
        all_ids.append(int(m.group(1)))
dupes = [x for x in all_ids if all_ids.count(x) > 1]
if dupes:
    print(f"ERROR: 重复 fileID: {set(dupes)}")
else:
    print("OK: 无重复 fileID")

# 检查悬空引用：remap 后的 fileID 引用但块不存在
defined_ids = set(all_ids)
dangling = 0
for b in output_blocks:
    for m in re.finditer(r'fileID:\s*(\d+)', b):
        ref = int(m.group(1))
        if ref in fid_map.values() and ref not in defined_ids:
            dangling += 1
if dangling > 0:
    print(f"WARNING: {dangling} 个 remap 后引用悬空")
else:
    print("OK: 无悬空引用")

# 列出所有 GameObject 名称
print("\nGameObject 列表:")
for b in output_blocks:
    if b.startswith('--- !u!1 '):
        m_name = re.search(r'm_Name: (.+)', b)
        if m_name:
            print(f"  {m_name.group(1).strip()}")

# 列出 PrefabInstance
for b in output_blocks:
    if b.startswith('--- !u!1001 '):
        m_src = re.search(r'm_SourcePrefab: \{fileID: \d+, guid: ([0-9a-f]+)', b)
        if m_src:
            print(f"  PrefabInstance -> guid: {m_src.group(1)}")
