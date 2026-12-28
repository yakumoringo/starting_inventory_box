"""Manual Workshop upload UI for starting_inventory_box (starting inventory box).

Purpose : Chinese user-facing flow for the manual upload wrappers
          upload_zh.bat / upload_en.bat: header, validation, confirmation,
          account-name prompt, SteamCMD launch and result message.
Inputs  : argv[1] = zh or en; upload_zh.vdf / upload_en.vdf in this directory;
          the generator found by its sentinel in this directory's *.py files;
          STEAMCMD_EXE / PATH / <C>..<Z>:\\STEAMCMD for steamcmd.exe;
          interactive stdin for the prompts.
Outputs : console messages and exit code: SteamCMD's own exit code after a
          launch, 1 on validation / account / SteamCMD-missing failure,
          2 when the user cancels.
Note    : only the Steam account name is asked for. Passwords, Steam Guard
          codes and tokens are never read, stored, logged or passed as
          arguments; SteamCMD itself prompts for them. UPLOAD_UI_NO_PAUSE=1
          skips the pause for automated tests; a non-tty stdin also skips it.
"""

import os
import re
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
VDF_ZH = os.path.join(HERE, "upload_zh.vdf")
VDF_EN = os.path.join(HERE, "upload_en.vdf")
APPID = "4348910"
ITEM_ID = "3857751828"
MOD_ID = "yuyuan.starting_inventory_box"
VISIBILITY = "2"
EXPECTED_VERSION = "0.2.2"
ACCOUNT_RE = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_.@-]*")

# The generator is located by the same marker the old BAT used. Split the
# marker so this helper itself never matches the *.py sentinel scan.
GENERATOR_MARKER = b"workshop-" + b"vdf-generator"
APPID_LINE = re.compile(r'^[ \t]*"appid"[ \t]+"([0-9]+)"[ \t]*\r?$', re.MULTILINE)
ITEM_LINE = re.compile(r'^[ \t]*"publishedfileid"[ \t]+"([^"]*)"[ \t]*\r?$', re.MULTILINE)

BAD_PACKAGE_LINES = (
    "校验失败：本脚本同目录下必须同时存在 upload_zh.vdf 与 upload_en.vdf，且能通过生成器的 --check zh 与 --check en 校验；"
    "两份 VDF 的 appid 必须都是 4348910，publishedfileid 必须都等于 3857751828，并且已安装 Python 3。",
    "请勿手改单份 VDF；如需更改条目 ID，请修改生成脚本中的 ITEM_ID 后重新生成两份 VDF。",
)
MISSING_STEAMCMD = (
    "找不到 SteamCMD。请把环境变量 STEAMCMD_EXE 设为 steamcmd.exe 的完整路径，"
    "或把 SteamCMD 安装到 C:\\STEAMCMD\\steamcmd.exe。本次没有上传任何内容。"
)
BAD_ACCOUNT = (
    "Steam 账号名无效：必须以字母、数字或下划线开头，后面只能包含字母、数字、下划线、点、@ 或连字符；"
    "这里不要输入密码。"
)
CANCELLED = "已取消，未启动 SteamCMD。"
NOT_STARTED = "未启动 SteamCMD。"
LANGUAGE_WARNING = "注意：一次只运行一种语言脚本，切换语言会改写同一条目的标题和简介。"


def _stdin_is_tty():
    try:
        return bool(sys.stdin.isatty())
    except (AttributeError, ValueError, OSError):
        return False


def ask(prompt):
    """Show prompt and read one line; return None on EOF or Ctrl+C."""
    interactive = _stdin_is_tty()
    try:
        answer = input(prompt)
    except (EOFError, KeyboardInterrupt):
        answer = None
    if not interactive:
        # Piped stdin is not echoed by a console; end the prompt line ourselves.
        print()
    return answer


def pause_if_interactive():
    """Mimic the old BAT pause: only for an interactive stdin unless disabled."""
    if os.environ.get("UPLOAD_UI_NO_PAUSE") == "1":
        return
    if not _stdin_is_tty():
        return
    print()
    try:
        input("请按 Enter 键继续...")
    except (EOFError, KeyboardInterrupt):
        print()


def fail():
    print(NOT_STARTED)
    pause_if_interactive()
    return 1


def find_generator():
    """Return the single *.py carrying the generator marker, else None."""
    matches = []
    try:
        names = sorted(os.listdir(HERE))
    except OSError:
        return None
    for name in names:
        if not name.lower().endswith(".py"):
            continue
        path = os.path.join(HERE, name)
        if not os.path.isfile(path):
            continue
        try:
            with open(path, "rb") as handle:
                data = handle.read()
        except OSError:
            continue
        if GENERATOR_MARKER in data:
            matches.append(path)
            if len(matches) > 1:
                return None
    return matches[0] if matches else None


def parse_vdf_ids(path):
    """Independently read (appid, publishedfileid) lines; None unless unique."""
    try:
        with open(path, "r", encoding="utf-8", newline="") as handle:
            text = handle.read()
    except (OSError, UnicodeError):
        return None
    appids = APPID_LINE.findall(text)
    item_ids = ITEM_LINE.findall(text)
    if len(appids) != 1 or len(item_ids) != 1:
        return None
    return appids[0], item_ids[0]


def validate():
    """Read-only validation; return the published id or None. Never uploads."""
    if not os.path.isfile(VDF_ZH) or not os.path.isfile(VDF_EN):
        return None
    generator = find_generator()
    if generator is None:
        return None
    for lang in ("zh", "en"):
        try:
            result = subprocess.run(
                [sys.executable, "-X", "utf8", generator, "--check", lang],
                cwd=HERE,
            )
        except OSError:
            return None
        if result.returncode != 0:
            return None
    ids = []
    for path in (VDF_ZH, VDF_EN):
        parsed = parse_vdf_ids(path)
        if parsed is None:
            return None
        appid, item_id = parsed
        if appid != APPID or item_id != ITEM_ID:
            return None
        ids.append(item_id)
    if len(ids) != 2 or ids[0] != ids[1] or ids[0] != ITEM_ID:
        return None
    return ITEM_ID


def find_steamcmd():
    """Return (absolute exe path, directory) or None in the documented order."""
    env_exe = os.environ.get("STEAMCMD_EXE", "")
    if env_exe:
        path = os.path.abspath(env_exe)
        if not os.path.isfile(path):
            return None
    else:
        found = shutil.which("steamcmd.exe")
        if found:
            path = os.path.abspath(found)
            if not os.path.isfile(path):
                return None
        else:
            path = None
            for letter in "CDEFGHIJKLMNOPQRSTUVWXYZ":
                candidate = letter + ":\\STEAMCMD\\steamcmd.exe"
                if os.path.isfile(candidate):
                    path = candidate
                    break
            if path is None:
                return None
    return path, os.path.dirname(path)


def header_lines(lang):
    label = "中文" if lang == "zh" else "英文"
    return [
        "-" * 60,
        "初始箱子 创意工坊上传  [%s]" % label,
        "游戏 %s   模组 %s   版本 %s" % (APPID, MOD_ID, EXPECTED_VERSION),
        "可见性 %s [隐藏]" % VISIBILITY,
        "当前 VDF：upload_%s.vdf（%s标题、简介和更新说明）" % (lang, label),
        "upload_zh.vdf 与 upload_en.vdf 必须指向同一个工坊条目。",
        "一次只运行一种语言脚本；切换语言会改写同一条目的标题和简介。",
        "-" * 60,
    ]


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, OSError, ValueError):
            pass
    if len(argv) != 1 or argv[0] not in ("zh", "en"):
        print("用法：请运行 upload_zh.bat 或 upload_en.bat。")
        return 2
    lang = argv[0]
    vdf = os.path.join(HERE, "upload_" + lang + ".vdf")

    for line in header_lines(lang):
        print(line)

    published_id = validate()
    if published_id is None:
        for line in BAD_PACKAGE_LINES:
            print(line)
        return fail()

    print("将更新现有工坊条目 %s（该条目由首次上传创建，重试后已上传成功）。" % published_id)
    print("本次上传会写入载荷、封面、标题、简介和更新说明。")
    print("若 SteamCMD 仍报 Timeout uploading manifest，直接重试本脚本即可，不要改成其它 ID 或新建条目。")
    print(LANGUAGE_WARNING)

    print()
    steamcmd = find_steamcmd()
    if steamcmd is None:
        print(MISSING_STEAMCMD)
        return fail()
    exe, exe_dir = steamcmd
    print('SteamCMD 路径："%s"' % exe)

    confirm = ask("请确认必要检查已通过并同意上传此 VDF？[Y/N] ")
    if confirm is None or confirm.strip().upper() != "Y":
        print(CANCELLED)
        return 2

    print("下面只输入 Steam 账号名。密码与 Steam Guard 请在 SteamCMD 自己的提示中输入。")
    account = ask("Steam 账号名 [留空取消]：")
    if account is None or account == "":
        print(CANCELLED)
        return 2
    if not ACCOUNT_RE.fullmatch(account):
        print(BAD_ACCOUNT)
        return fail()

    # Recheck after confirmation/account entry in case files changed meanwhile.
    published_id = validate()
    if published_id is None:
        for line in BAD_PACKAGE_LINES:
            print(line)
        return fail()

    args = [exe, "+login", account, "+workshop_build_item", vdf, "+quit"]
    try:
        result = subprocess.run(args, cwd=exe_dir)
    except OSError as exc:
        print("SteamCMD 启动失败：%s" % exc)
        return fail()
    code = result.returncode

    print()
    print("SteamCMD 退出码：%s。请检查 SteamCMD 输出和工坊页面后再决定是否重试。" % code)
    print(
        "若上传失败或结果不明，请先检查工坊条目 %s 的现状并保留该条目 ID；"
        "若报错 Timeout uploading manifest，直接重试本脚本即可，不要改成其它 ID 或新建条目。"
        % published_id
    )
    print(LANGUAGE_WARNING)
    pause_if_interactive()
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
