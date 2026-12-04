#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""TokenHub 大模型调用工具（腾讯云聚合平台，OpenAI Chat Completions 协议兼容）。

用途：项目开发工具链——离线生成文案 / 命名 / 表格数据等，不进游戏包。

配置（优先级从高到低）：
  1) 环境变量 TOKENHUB_API_KEY
  2) 本脚本同目录 tokenhub.local.json 的 api_key 字段
     （该文件已进 .gitignore，绝不入库；密钥形如 sk-xxxx，在 TokenHub 控制台复制）

用法示例：
  python tokenhub.py "给这只火焰精灵起 3 个名字，风格活泼"
  python tokenhub.py -m kimi-k3.1-pro -s "你是游戏文案策划" "写一段 Boss 出场台词"
  python tokenhub.py -f prompt.txt -o reply.md
  python tokenhub.py --list-models

接口信息（2026-12-04 核对官方文档）：
  广州站  https://tokenhub.tencentcloudmaas.com/v1/chat/completions
  备用站  https://tokenhub.tencentcloudmaas.tech/v1（默认站不可用时改 base_url）
  鉴权    Authorization: Bearer <api_key>
"""

import argparse
import json
import os
import sys
import urllib.error
import urllib.request
from pathlib import Path

BASE_URL = "https://tokenhub.tencentmaas.com/v1"  # 广州站（官方 131902 文档口径）
DEFAULT_MODEL = "glm-5.3-flash"
CONFIG_PATH = Path(__file__).resolve().parent / "tokenhub.local.json"


def die(msg):
    print("[TokenHub] " + msg, file=sys.stderr)
    sys.exit(1)


def load_config():
    cfg = {"api_key": "", "base_url": BASE_URL, "model": DEFAULT_MODEL}
    if CONFIG_PATH.exists():
        try:
            data = json.loads(CONFIG_PATH.read_text(encoding="utf-8-sig"))
        except (OSError, json.JSONDecodeError) as e:
            die(f"配置文件读取/解析失败：{CONFIG_PATH}\n{e}")
        if not isinstance(data, dict):
            die(f"配置文件必须是 JSON 对象：{CONFIG_PATH}")
        for k in ("api_key", "base_url", "model"):
            if data.get(k):
                cfg[k] = str(data[k]).strip()
    env_key = os.environ.get("TOKENHUB_API_KEY", "").strip()
    if env_key:
        cfg["api_key"] = env_key
    if not cfg["api_key"]:
        die(
            "缺少 API Key。二选一：\n"
            "  1) 把控制台复制的 sk- 密钥填进 " + str(CONFIG_PATH) + " 的 api_key 字段\n"
            "  2) 设置环境变量 TOKENHUB_API_KEY"
        )
    return cfg


def request_api(cfg, path, payload=None, timeout=180):
    url = cfg["base_url"].rstrip("/") + path
    headers = {"Authorization": "Bearer " + cfg["api_key"]}
    if payload is not None:
        headers["Content-Type"] = "application/json"
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        req = urllib.request.Request(url, data=body, headers=headers, method="POST")
    else:
        req = urllib.request.Request(url, headers=headers, method="GET")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        try:
            body_text = e.read().decode("utf-8", errors="replace")
        except Exception:
            body_text = "<无响应体>"
        hint = {
            401: "API Key 无效，或 Key 与站点不匹配（广州站的 Key 只能配广州站地址）",
            402: "模型服务未开通或配额不足：先去 TokenHub 控制台开通该模型",
            429: "触发限流：等待后重试，响应体里可能带 Retry-After",
        }.get(e.code, "")
        die(f"HTTP {e.code}  {url}\n响应体：{body_text}\n{hint}")
    except urllib.error.URLError as e:
        die(f"网络错误：{e.reason}（DNS 首次解析常失败，重跑一次通常就好）")


def chat(cfg, prompt, system=None, model=None, temperature=None, raw=False, timeout=180):
    messages = []
    if system:
        messages.append({"role": "system", "content": system})
    messages.append({"role": "user", "content": prompt})
    payload = {"model": model, "messages": messages, "stream": False}
    if temperature is not None:
        payload["temperature"] = temperature
    data = request_api(cfg, "/chat/completions", payload, timeout=timeout)
    if raw:
        return json.dumps(data, ensure_ascii=False, indent=2)
    try:
        content = data["choices"][0]["message"]["content"]
    except (KeyError, IndexError):
        die("返回里没有 choices[0].message.content，原始返回：\n"
            + json.dumps(data, ensure_ascii=False, indent=2))
    return content or ""


def list_models(cfg, timeout=60):
    data = request_api(cfg, "/models", timeout=timeout)
    items = data.get("data") or []
    ids = sorted(str(m.get("id")) for m in items if m.get("id"))
    if not ids:
        die("models 接口没返回模型列表，原始返回：\n"
            + json.dumps(data, ensure_ascii=False, indent=2))
    return "\n".join(ids)


def main():
    parser = argparse.ArgumentParser(
        prog="tokenhub.py",
        description="腾讯云 TokenHub 大模型调用工具（开发工具链用，不进游戏包）",
    )
    parser.add_argument("prompt", nargs="?", help="提示词文本；与 --file 二选一")
    parser.add_argument("-s", "--system", help="system 提示词（人设/规则）")
    parser.add_argument("-m", "--model", help=f"模型 ID，默认 {DEFAULT_MODEL}")
    parser.add_argument("-f", "--file", help="从文件读取提示词（UTF-8）")
    parser.add_argument("-o", "--out", help="把回答写入该文件（UTF-8）")
    parser.add_argument("-t", "--temperature", type=float, default=None)
    parser.add_argument("--timeout", type=int, default=180, help="请求超时秒数，默认 180")
    parser.add_argument("--raw", action="store_true", help="打印原始 JSON 响应")
    parser.add_argument("--list-models", action="store_true", help="列出账号可用模型后退出")
    args = parser.parse_args()

    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8")
        except Exception:
            pass

    cfg = load_config()
    model = args.model or cfg["model"]

    if args.list_models:
        print(list_models(cfg, timeout=args.timeout))
        return

    if args.file:
        try:
            prompt = Path(args.file).read_text(encoding="utf-8-sig")
        except OSError as e:
            die(f"提示词文件读取失败：{args.file}\n{e}")
    elif args.prompt:
        prompt = args.prompt
    else:
        die("没有提示词：传位置参数或用 --file 指定文件（--help 看示例）")

    answer = chat(
        cfg,
        prompt,
        system=args.system,
        model=model,
        temperature=args.temperature,
        raw=args.raw,
        timeout=args.timeout,
    )

    if args.out:
        out_path = Path(args.out)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(answer, encoding="utf-8")
        print(f"已写入 {out_path.resolve()}（{len(answer)} 字）")
    else:
        print(answer)


if __name__ == "__main__":
    main()
