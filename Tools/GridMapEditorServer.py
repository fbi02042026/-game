# -*- coding: utf-8 -*-
"""格子地图编辑器 · 本地服务

作用：把草稿写到磁盘文件 Tools/GridMapEditor.draft.json，
彻底摆脱浏览器 localStorage（页面一重载就丢）的问题。

启动：python Tools/GridMapEditorServer.py
然后浏览器打开 http://127.0.0.1:8765/
"""
import os
import io
import json
import time
import shutil
import http.server
import socketserver
import webbrowser

ROOT = r"Y:/PixelAdventureTown"
TOOLS = os.path.join(ROOT, "Tools")
HTML = os.path.join(TOOLS, "GridMapEditor.html")
DRAFT = os.path.join(TOOLS, "GridMapEditor.draft.json")
# 🔴 历史副本目录：每次手动保存 / 清稿前自动留一份，永不自动删除，可随时找回。
HISTORY = os.path.join(TOOLS, "GridMapEditor.draft.history")
PORT = 8765


def _keep_history():
    """把改前的 draft.json 复制成带时间戳的历史副本。返回副本名或 None。"""
    if not os.path.isfile(DRAFT):
        return None
    try:
        if not os.path.isdir(HISTORY):
            os.makedirs(HISTORY)
        stamp = time.strftime("%Y%m%d_%H%M%S")
        name = stamp + ".json"
        dst = os.path.join(HISTORY, name)
        n = 1
        while os.path.exists(dst):  # 同一秒多次保存不覆盖
            name = "%s_%d.json" % (stamp, n)
            dst = os.path.join(HISTORY, name)
            n += 1
        shutil.copy2(DRAFT, dst)
        return name
    except Exception:
        return None


def _send(handler, code, obj):
    body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
    handler.send_response(code)
    handler.send_header("Content-Type", "application/json; charset=utf-8")
    handler.send_header("Content-Length", str(len(body)))
    handler.send_header("Cache-Control", "no-store")
    handler.end_headers()
    handler.wfile.write(body)


class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=TOOLS, **kwargs)

    def log_message(self, fmt, *args):
        pass  # 静默，避免刷屏

    def do_GET(self):
        if self.path.startswith("/api/draft"):
            if not os.path.isfile(DRAFT):
                _send(self, 404, {"ok": False, "reason": "no draft"})
                return
            try:
                with io.open(DRAFT, encoding="utf-8") as f:
                    doc = json.load(f)
                _send(self, 200, doc)
            except Exception as e:
                _send(self, 500, {"ok": False, "reason": str(e)})
            return
        if self.path.startswith("/api/status"):
            hist = sorted(os.listdir(HISTORY)) if os.path.isdir(HISTORY) else []
            _send(self, 200, {"ok": True, "mode": "disk", "draft": os.path.isfile(DRAFT),
                              "history": hist})
            return
        if self.path.startswith("/api/history/"):
            name = self.path.split("/api/history/", 1)[1].split("?")[0]
            # 只许读纯文件名，挡住路径穿越
            if "/" in name or "\\" in name or ".." in name or not name.endswith(".json"):
                _send(self, 400, {"ok": False, "reason": "bad name"})
                return
            p = os.path.join(HISTORY, name)
            if not os.path.isfile(p):
                _send(self, 404, {"ok": False, "reason": "no such history"})
                return
            with io.open(p, encoding="utf-8") as f:
                _send(self, 200, json.load(f))
            return
        if self.path in ("/", "/index.html", "/GridMapEditor.html"):
            if not os.path.isfile(HTML):
                self.send_error(404, "GridMapEditor.html not built")
                return
            with open(HTML, "rb") as f:
                body = f.read()
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)
            return
        super().do_GET()

    def do_POST(self):
        if self.path.startswith("/api/reset"):
            try:
                # 🔴 清稿前先留历史副本，误点「恢复初始版」也能找回
                backed = _keep_history()
                if os.path.isfile(DRAFT):
                    os.remove(DRAFT)
                _send(self, 200, {"ok": True, "backed": backed})
            except Exception as e:
                _send(self, 500, {"ok": False, "reason": str(e)})
            return
        if self.path.startswith("/api/history/restore"):
            # 从历史副本还原成当前草稿（不删历史，可反复回滚）
            try:
                n = int(self.headers.get("Content-Length", "0"))
                name = json.loads(self.rfile.read(n).decode("utf-8")).get("name", "")
                if "/" in name or "\\" in name or ".." in name or not name.endswith(".json"):
                    raise ValueError("bad history name")
                p = os.path.join(HISTORY, name)
                if not os.path.isfile(p):
                    raise ValueError("no such history")
                _keep_history()  # 还原前也把当前稿留一份，双向可回退
                shutil.copy2(p, DRAFT)
                _send(self, 200, {"ok": True, "restored": name})
            except Exception as e:
                _send(self, 400, {"ok": False, "reason": str(e)})
            return
        if self.path.startswith("/api/draft"):
            try:
                n = int(self.headers.get("Content-Length", "0"))
                raw = self.rfile.read(n).decode("utf-8")
                doc = json.loads(raw)
                if doc.get("cols") != 28 or doc.get("rows") != 27:
                    raise ValueError("草稿尺寸不符，拒绝写入")
                if not isinstance(doc.get("cells"), list) or len(doc["cells"]) != 28 * 27 * 5:
                    raise ValueError("草稿格数不符，拒绝写入")
                # 🔴 只有显式带 history=1（手动点保存）才留历史副本；
                #    涂抹时的自动保存不留，避免历史爆炸。
                backed = _keep_history() if "history=1" in self.path else None
                tmp = DRAFT + ".tmp"
                with io.open(tmp, "w", encoding="utf-8", newline="\n") as f:
                    f.write(json.dumps(doc, ensure_ascii=False, separators=(",", ":")))
                os.replace(tmp, DRAFT)  # 原子替换，避免半截文件
                _send(self, 200, {"ok": True, "t": doc.get("t", 0), "backed": backed})
            except Exception as e:
                _send(self, 400, {"ok": False, "reason": str(e)})
            return
        self.send_error(404)


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


if __name__ == "__main__":
    port = PORT
    for _ in range(20):
        try:
            srv = Server(("127.0.0.1", port), Handler)
            break
        except OSError:
            port += 1
    else:
        raise SystemExit("找不到可用端口")
    url = "http://127.0.0.1:%d/" % port
    print("格子地图编辑器已启动：", url)
    print("草稿文件：", DRAFT, "（写到磁盘，刷新/重建页面都不丢）")
    try:
        webbrowser.open(url)
    except Exception:
        pass
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        print("\n已停止")
