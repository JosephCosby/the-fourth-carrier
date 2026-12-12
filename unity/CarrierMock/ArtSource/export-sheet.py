# <sheet>-sheet.html を透明背景で撮影し、同名 JSON の矩形で Assets/Art/Textures/ へ切り出す。
# 使い方: python ArtSource/export-sheet.py [h6|h3] [--check]（省略時は h6、CarrierMock 直下で）
# --check は保存せず各部品が空でないかだけ見る（作業コピーには Textures が無いので、実装役はこれで確かめる）
import json, os, re, subprocess, sys, tempfile
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EDGE = r"C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"
args = [a for a in sys.argv[1:] if a != "--check"]
check_only = "--check" in sys.argv
sheet_name = args[0] if args else "h6"
if not re.fullmatch(r"[A-Za-z0-9_-]+", sheet_name):
    raise ValueError("シート名は英数字・ハイフン・アンダースコアだけにしてください")
sheet_path = os.path.join(ROOT, "ArtSource", sheet_name + "-sheet.json")
html_path = os.path.join(ROOT, "ArtSource", sheet_name + "-sheet.html")
if not os.path.isfile(sheet_path) or not os.path.isfile(html_path):
    raise FileNotFoundError("シート定義または HTML がありません: " + sheet_name)
with open(sheet_path, encoding="utf-8") as source:
    sheet = json.load(source)
shot = os.path.join(tempfile.gettempdir(), sheet_name + "-sheet-shot.png")
html = "file:///" + html_path.replace(os.sep, "/")
# headless Edge は指定より高さが伸びるので 100px 余分に撮って上から切る（Save-HtmlShot.ps1 と同じ罠）
subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--default-background-color=00000000",
                "--force-device-scale-factor=1", f"--window-size={sheet['width']},{sheet['height'] + 100}",
                f"--screenshot={shot}", html], check=True, timeout=90, capture_output=True)
im = Image.open(shot).convert("RGBA")
for part in sheet["parts"]:
    box = (part["x"], part["y"], part["x"] + part["w"], part["y"] + part["h"])
    crop = im.crop(box)
    assert crop.getbbox(), f"{part['name']} が空"
    if not check_only:
        crop.save(os.path.join(ROOT, "Assets", "Art", "Textures", part["name"] + ".png"))
    print(part["name"], crop.size)
os.remove(shot)
