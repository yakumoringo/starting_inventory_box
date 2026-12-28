"""Generate and verify the Workshop VDFs for starting_inventory_box.

Purpose : build upload_zh.vdf / upload_en.vdf from the two BBCode description
          sources so the local paths, title, changenote and description stay
          in sync, and verify the local upload payload before any manual use.
Inputs  : 简介_BBCode_中文.txt / 简介_BBCode_English.txt (next to this file)
          ../manifest.xml and ../artifacts/current/ (payload source)
          上传内容/yuyuan.starting_inventory_box/ (payload copy)
          上传内容/preview.png (1280x720 PNG cover)
Outputs : upload_zh.vdf / upload_en.vdf (next to this file)
          --check zh / --check en only verifies the selected VDF read-only.
Note    : never runs SteamCMD and never uploads. Both VDFs target the existing
          Workshop item 3857751828, created by the first upload attempt (which
          timed out uploading the manifest) and populated when the retry under
          the same ID succeeded; ITEM_ID is enforced and the first-publish
          placeholder 0 is no longer used.

Rules:
  * contentfolder / previewfile are derived from __file__, so a workspace
    rename only needs a re-run, never a path edit.
  * description keeps real newlines; ASCII double quotes and backslashes are
    rejected (use curly quotes and forward slashes), never backslash-escaped.
  * a round-trip parser below asserts the written file reads back exactly.
"""

# workshop-vdf-generator starting_inventory_box sentinel: upload_ui.py locates
# this file by this marker so it never hardcodes a non-ASCII name. The BATs are
# pure ASCII wrappers; all Chinese UI lives in UTF-8 upload_ui.py.

import argparse
import io
import os
import struct
import sys
from pathlib import Path
from xml.etree import ElementTree

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
APPID = "4348910"
# Existing Workshop item (created by the first upload attempt; retry succeeded); never reset to 0.
ITEM_ID = "3857751828"
VISIBILITY = "2"
EXPECTED_VERSION = "0.2.2"
MOD_ID = "yuyuan.starting_inventory_box"
ASSEMBLY = "StartingInventoryBox.dll"
PAYLOAD = os.path.join(HERE, "上传内容")
CONTENT = os.path.join(PAYLOAD, MOD_ID)
PREVIEW = os.path.join(PAYLOAD, "preview.png")
BUILD = os.path.join(ROOT, "artifacts", "current")
PREVIEW_SIZE = (1280, 720)
EXPECTED_FILES = {
    "manifest.xml",
    ASSEMBLY,
    "Textures/Items/starting_inventory_box_items.png",
    "Textures/Items/starting_inventory_box_machines.png",
}

JOBS = [
    dict(vdf="upload_zh.vdf", desc="简介_BBCode_中文.txt",
         title="初始箱子 v0.2.2｜把开局杂物先收好",
         note="冻结遮罩改为覆盖物品所占格子；开局负面特质的不可移除垃圾不再被收入箱子。"),
    dict(vdf="upload_en.vdf", desc="简介_BBCode_English.txt",
         title="Starting Inventory Boxes v0.2.2 | Keep Your Starter Haul in Check",
         note="Frozen tint now covers occupied grid cells; immovable trashed piles from negative starting perks are no longer boxed."),
]


def _where(value, needle):
    pos = value.index(needle)
    before = value[:pos]
    return before.count("\n") + 1, len(before.rsplit("\n", 1)[-1]) + 1


def validate_text(name, value, multiline=False):
    if not isinstance(value, str) or not value.strip():
        raise SystemExit("%s 不能为空。" % name)
    if "\r" in value:
        line, col = _where(value, "\r")
        raise SystemExit("%s 含 CR（第 %d 行第 %d 列）；请统一成 LF 后重试。" % (name, line, col))
    if not multiline and "\n" in value:
        line, col = _where(value, "\n")
        raise SystemExit("%s 必须是单行文本（第 %d 行后出现换行）。" % (name, line))
    if '"' in value:
        line, col = _where(value, '"')
        raise SystemExit("%s 含 ASCII 双引号（第 %d 行第 %d 列）；请改源文为弯引号，不要转义。" % (name, line, col))
    if "\\" in value:
        line, col = _where(value, "\\")
        raise SystemExit("%s 含反斜杠（第 %d 行第 %d 列）；路径请用 /，不要转义。" % (name, line, col))


def validate_path(name, value, kind):
    value = value.replace("\\", "/")
    validate_text(name, value, multiline=False)
    if not os.path.isabs(value):
        raise SystemExit("%s 不是绝对路径: %s" % (name, value))
    check = os.path.isdir if kind == "dir" else os.path.isfile
    if not check(value):
        raise SystemExit("%s 不存在或类型不符: %s" % (name, value))
    return value


def read_desc(path):
    txt = io.open(path, encoding="utf-8").read()
    txt = txt.replace("\r\n", "\n").replace("\r", "\n")
    txt = txt.strip("\n")
    validate_text("description", txt, multiline=True)
    return txt


def build(job, desc):
    validate_text("title", job["title"])
    validate_text("changenote", job["note"])
    validate_text("description", desc, multiline=True)
    content = validate_path("contentfolder", CONTENT, "dir")
    preview = validate_path("previewfile", PREVIEW, "file")
    out = ['"workshopitem"', "{",
           '\t"appid"\t\t\t"%s"' % APPID,
           '\t"publishedfileid"\t\t"%s"' % ITEM_ID,
           '\t"contentfolder"\t\t"%s"' % content,
           '\t"previewfile"\t\t"%s"' % preview,
           '\t"visibility"\t\t"%s"' % VISIBILITY,
           '\t"title"\t\t\t"%s"' % job["title"],
           '\t"changenote"\t\t"%s"' % job["note"],
           '\t"description"\t\t"%s"' % desc,
           "}"]
    return "\n".join(out) + "\n"


def parse(txt):
    """Minimal KeyValues reader used only to assert the round trip."""
    i, n = 0, len(txt)

    def skip_ws():
        nonlocal i
        while i < n and txt[i] in " \t\r\n":
            i += 1

    def read_string():
        nonlocal i
        skip_ws()
        if i >= n or txt[i] != '"':
            raise ValueError("expected quote at %d" % i)
        i += 1
        buf = []
        while True:
            if i >= n:
                raise ValueError("unterminated string")
            c = txt[i]
            if c == "\\":
                nxt = txt[i + 1] if i + 1 < n else ""
                buf.append({"n": "\n", "t": "\t", "\\": "\\", '"': '"'}.get(nxt, nxt))
                i += 2
            elif c == '"':
                i += 1
                return "".join(buf)
            else:
                buf.append(c)
                i += 1

    skip_ws()
    key = read_string()
    skip_ws()
    if i >= n or txt[i] != "{":
        raise ValueError("expected { at %d" % i)
    i += 1
    node = {}
    while True:
        skip_ws()
        if i >= n:
            raise ValueError("unterminated block")
        if txt[i] == "}":
            i += 1
            break
        k = read_string()
        if k in node:
            raise ValueError("duplicate key %s" % k)
        node[k] = read_string()
    skip_ws()
    if i != n:
        raise ValueError("trailing data at %d" % i)
    return key, node


def verify_description(job, desc, version):
    first = desc.split("\n", 1)[0]
    if not first.startswith("[h1]") or not first.endswith("[/h1]") or ("v" + version) not in first:
        raise SystemExit("简介开头 [h1] 标题缺少版本 v%s：%s" % (version, job["desc"]))


def verify_preview():
    p = Path(PREVIEW)
    if not p.is_file():
        raise SystemExit("缺少封面 PNG：" + PREVIEW)
    data = p.read_bytes()
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise SystemExit("封面不是有效的 PNG 文件：" + PREVIEW)
    if len(data) < 24 or data[12:16] != b"IHDR":
        raise SystemExit("封面缺少 PNG IHDR 头：" + PREVIEW)
    width, height = struct.unpack(">II", data[16:24])
    if (width, height) != PREVIEW_SIZE:
        raise SystemExit("封面尺寸为 %dx%d，要求 %dx%d" % (width, height, PREVIEW_SIZE[0], PREVIEW_SIZE[1]))
    try:
        from PIL import Image
    except ImportError:
        return "%dx%d PNG (IHDR)" % (width, height)
    with Image.open(p) as im:
        if im.format != "PNG" or im.size != PREVIEW_SIZE:
            raise SystemExit("封面打开后格式或尺寸不符：" + PREVIEW)
        im.load()
        mode = im.mode
    return "%dx%d PNG (%s)" % (width, height, mode)


def verify_payload():
    content = Path(CONTENT)
    if not content.is_dir():
        raise SystemExit("缺少载荷目录：" + CONTENT)
    actual = {p.relative_to(content).as_posix() for p in content.rglob("*") if p.is_file()}
    if actual != EXPECTED_FILES:
        raise SystemExit("载荷目录文件集合不符：%s" % sorted(actual))
    build = Path(BUILD)
    for rel in sorted(EXPECTED_FILES):
        src = build / rel
        dst = content / rel
        if not src.is_file() or src.stat().st_size == 0 or dst.is_symlink() or dst.read_bytes() != src.read_bytes():
            raise SystemExit("载荷与仓库构建不一致，请重新打包 " + rel)
    if content.joinpath("manifest.xml").read_bytes() != Path(ROOT, "manifest.xml").read_bytes():
        raise SystemExit("载荷 manifest.xml 与模组根清单不一致")
    manifest = ElementTree.parse(content / "manifest.xml")
    if manifest.findtext("ID") != MOD_ID:
        raise SystemExit("清单 ID 不是 " + MOD_ID)
    if manifest.findtext("ModVersion") != EXPECTED_VERSION:
        raise SystemExit("清单版本不是 " + EXPECTED_VERSION)
    if manifest.findtext("Assemblies/Assembly") != ASSEMBLY:
        raise SystemExit("清单 Assembly 不是 " + ASSEMBLY)
    verify_preview()
    return EXPECTED_VERSION


def main(argv=None):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, OSError):
            pass
    parser = argparse.ArgumentParser(description="生成或只读校验 初始箱子 工坊 VDF")
    parser.add_argument("--check", choices=("zh", "en"), help="只读校验，不改写 VDF")
    args = parser.parse_args(argv)
    version = verify_payload()
    preview_info = verify_preview()
    prepared = []
    for job in JOBS:
        if args.check and job["vdf"] != "upload_" + args.check + ".vdf":
            continue
        if ("v" + version) not in job["title"]:
            raise SystemExit("标题版本与清单不符 " + job["vdf"])
        desc = read_desc(os.path.join(HERE, job["desc"]))
        verify_description(job, desc, version)
        txt = build(job, desc)
        raw = txt.encode("utf-8")
        if raw.startswith(b"\xef\xbb\xbf") or b"\r" in raw or b"\\" in raw:
            raise SystemExit("生成结果含 BOM、CR 或反斜杠 " + job["vdf"])
        prepared.append((job, desc, raw))
    # 先校验并构造全部目标，全部通过后才写盘；任一源文不合法时不留下半套 VDF。
    for job, desc, raw in prepared:
        path = Path(HERE, job["vdf"])
        if not args.check:
            path.write_bytes(raw)
    for job, desc, raw in prepared:
        path = Path(HERE, job["vdf"])
        if path.read_bytes() != raw:
            raise SystemExit("VDF 与当前版本、简介或目标条目不符，请重新生成 " + path.name)
        actual = raw.decode("utf-8")
        root, node = parse(actual)
        expected_content = CONTENT.replace("\\", "/")
        expected_preview = PREVIEW.replace("\\", "/")
        if (root != "workshopitem"
                or node.get("description") != desc
                or node.get("appid") != APPID
                or node.get("publishedfileid") != ITEM_ID
                or node.get("visibility") != VISIBILITY
                or node.get("title") != job["title"]
                or node.get("changenote") != job["note"]
                or node.get("contentfolder") != expected_content
                or node.get("previewfile") != expected_preview):
            raise SystemExit("VDF 回读校验失败 " + path.name)
        print("%s OK | %s | app %s | item %s | visibility %s | version %s"
              % (path.name, node["title"], APPID, ITEM_ID, VISIBILITY, version))
        print("changenote: " + node["changenote"])
    if args.check:
        print("Read-only check (%s): no VDF was rewritten." % args.check)
    print("Content:", CONTENT)
    print("Preview:", preview_info, PREVIEW)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, ElementTree.ParseError, UnicodeError) as exc:
        raise SystemExit("检查失败 " + str(exc)) from exc
