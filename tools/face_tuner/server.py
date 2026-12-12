# 人の組み合わせを目で見て直す道具の配り手。今のラフ画の元の SVG（gpt-run/astra-*.svg）を部品に分けて渡し、
# 直した値を組み合わせごとに face-tuning.json へ保存する。部品は新しく描かない（メモリ econ-tycoon-person-art-sketch-only）。
# 使い方: python tools/face_tuner/server.py [--port 8795] [--host 127.0.0.1]
import argparse
import json
import os
import re
import sys
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SKETCH = os.path.join(ROOT, 'scratch', 'dec097', 'immersion', 'people-sketch')
SRC = os.path.join(SKETCH, 'gpt-run')
DATA = os.path.join(ROOT, 'unity', 'CarrierMock', 'ArtSource', 'face-tuning.json')
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SKETCH)
sys.path.insert(0, os.path.join(SKETCH, 'compose'))
import kuzeify as kz  # noqa: E402
import collar  # noqa: E402
import blush  # noqa: E402
from gpt_assign import FACES  # noqa: E402
import compose_people as cp  # noqa: E402

LOCK = threading.Lock()


def scoped(svg, sid):
    # 元ごとに id を変える（グラデーション・マスクの id が元どうしで重なるため）
    ids = set(re.findall(r'\bid="([^"]+)"', svg)) - set(cp.GROUPS)
    for i in sorted(ids, key=len, reverse=True):
        svg = re.sub(r'\bid="%s"' % re.escape(i), f'id="{sid}-{i}"', svg)
        svg = svg.replace(f'url(#{i})', f'url(#{sid}-{i})').replace(f'href="#{i}"', f'href="#{sid}-{i}"')
    return svg


def styled(svg):
    # ゲームの絵と同じ塗り: 全体を久世調にし、服の塗りだけ元の色に戻す（compose_people.style_composed と同じ）
    body = cp.group_of(svg, 'body')
    fills = iter(re.findall(r'fill="(#[0-9a-fA-F]{3,6})"', body[1]))
    out = kz.kuzeify(svg, 0.3, 0.25)
    return re.sub(r'<g\b[^>]*\bid="body"[^>]*>[\s\S]*?</g>',
                  lambda m: re.sub(r'fill="#[0-9a-fA-F]{3,6}"', lambda _: f'fill="{next(fills)}"', m.group(0)), out, count=1)


def load():
    out = {}
    for sid, s in cp.load_sources(SRC).items():
        raw = open(os.path.join(SRC, f'astra-{sid}.svg'), encoding='utf-8').read()
        if not os.environ.get('FACE_KEEP_BLUSH') and not blush.keeps_blush(s['sex'], s['decade']):  # 40 代以上の男性は頬の赤みを外す（色を落とす前に・blush.py）
            raw = blush.strip_blush(raw)
        svg = scoped(styled(raw), sid)
        groups = {}
        for gid in cp.GROUPS:
            g = cp.group_of(svg, gid)
            groups[gid] = [g[0][:-2] + '>' if g[0].endswith('/>') else g[0], g[1]]
        if not os.environ.get('FACE_NO_COLLAR'):  # 検収の「直す前」の絵は襟の直しを外して描く
            groups['body'][1] = collar.collar_over_knot(groups['body'][1])
        out[sid] = dict(sex=s['sex'], decade=s['decade'], hasGlasses=s['has_glasses'], width=s['width'],
                        defs=re.findall(r'<defs\b[\s\S]*?</defs>', svg), groups=groups)
    return out


def read_data():
    if not os.path.exists(DATA):
        return {}
    return json.load(open(DATA, encoding='utf-8'))


class H(BaseHTTPRequestHandler):
    def _send(self, code, body, ctype):
        b = body if isinstance(body, bytes) else body.encode('utf-8')
        self.send_response(code)
        self.send_header('Content-Type', ctype)
        self.send_header('Cache-Control', 'no-store')
        self.send_header('Content-Length', str(len(b)))
        self.end_headers()
        self.wfile.write(b)

    def log_message(self, *a):
        pass

    def do_GET(self):
        p = self.path.split('?')[0]
        if p in ('/', '/index.html'):
            return self._send(200, open(os.path.join(HERE, 'index.html'), encoding='utf-8').read(), 'text/html; charset=utf-8')
        if p == '/api/sources':
            return self._send(200, json.dumps(SOURCES, ensure_ascii=False), 'application/json')
        if p == '/api/data':
            with LOCK:
                return self._send(200, json.dumps(read_data(), ensure_ascii=False), 'application/json')
        m = re.fullmatch(r'/ref/(\d\d-\d)\.png', p)
        if m and os.path.exists(os.path.join(SRC, f'astra-{m.group(1)}.png')):
            return self._send(200, open(os.path.join(SRC, f'astra-{m.group(1)}.png'), 'rb').read(), 'image/png')
        self._send(404, 'not found', 'text/plain')

    def do_POST(self):
        if self.path != '/api/save':
            return self._send(404, 'not found', 'text/plain')
        rec = json.loads(self.rfile.read(int(self.headers['Content-Length'])).decode('utf-8'))
        key = '|'.join(rec[k] or '-' for k in ('hair', 'face', 'body', 'glasses'))
        with LOCK:
            data = read_data()
            data[key] = rec
            tmp = DATA + '.tmp'
            json.dump(data, open(tmp, 'w', encoding='utf-8'), ensure_ascii=False, indent=1, sort_keys=True)
            os.replace(tmp, DATA)
        self._send(200, json.dumps({'saved': key, 'count': len(data)}), 'application/json')


if __name__ == '__main__':
    ap = argparse.ArgumentParser()
    ap.add_argument('--port', type=int, default=8795)
    ap.add_argument('--host', default='127.0.0.1')
    a = ap.parse_args()
    SOURCES = load()
    print('sources', len(SOURCES), 'ready', a.port, flush=True)
    ThreadingHTTPServer((a.host, a.port), H).serve_forever()
