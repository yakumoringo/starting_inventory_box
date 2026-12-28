# 初始箱子 v0.2.2 创意工坊上传说明

本目录是《深空当铺》（AppID `4348910`）模组 `yuyuan.starting_inventory_box` 的本地创意工坊上传素材，当前准备好的版本为 `0.2.2`：本地载荷、简介与上传脚本已更新至 0.2.2（VDF 已用本生成器重建并通过 `--check`），**v0.2.2 尚未上传**；此前的 v0.2.1 从未上传，v0.2.2 尚未实机重测。工坊条目 `3857751828` 已有的成功上传记录属于此前的 v0.2.0（历史见下）。工坊条目 `3857751828` 已存在：2026-12-17 23:57:56 SteamCMD 首次上传时创建该条目，2026-12-18 00:00:45 因 `Timeout uploading manifest (size 1067)` 失败；随后同一 ID 重试，00:18:42 开始上传 → 00:19:08 `ManifestID 7914135226687732545` → 00:19:09 `Upload finished ... OK`，v0.2.0 由此成功上传并填充内容（历史记录）。本目录脚本继续固定**更新这个已有条目**，不再使用首次发布占位 `0`。AI 不会自动运行上传脚本、不会登录 Steam，也不会执行 SteamCMD 上传任何内容；上传只能由你本人在本机完成。

## 目录内文件

| 文件 | 作用 |
|---|---|
| `简介_BBCode_中文.txt` / `简介_BBCode_English.txt` | 中/英文 BBCode 简介源；VDF 的 `description` 由生成器从这里整份读入 |
| `上传内容/yuyuan.starting_inventory_box/` | 模组载荷，仅含 `manifest.xml`、`StartingInventoryBox.dll`、`Textures/Items/starting_inventory_box_items.png`、`Textures/Items/starting_inventory_box_machines.png`；`Textures/Items` 下两张 PNG 是运行时贴图，不能省略 |
| `上传内容/preview.png` | 工坊封面，1280×720 PNG（RGB），由 `上传内容/初始箱子_霓虹封面.png` 复制而来（源文件保留） |
| `生成上传VDF.py` | 从简介源整份重建两份 VDF；也校验载荷、封面、清单版本和简介标题；`ITEM_ID` 固定为 `3857751828` |
| `upload_zh.vdf` / `upload_en.vdf` | 中文/英文 VDF；两份的 `publishedfileid` 均为 `3857751828` |
| `upload_zh.bat` / `upload_en.bat` | 手动上传入口，二选一运行；纯 ASCII + CRLF 的薄包装，只调用同目录 `upload_ui.py`（不内嵌中文） |
| `upload_ui.py` | 中文界面、校验、账号名询问与 SteamCMD 启动逻辑；UTF-8（无 BOM），由两个 bat 以 `py -3 -X utf8` 调用 |

## 当前发布信息

- AppID：`4348910`
- 模组 ID：`yuyuan.starting_inventory_box`
- 版本：`0.2.2`（以 `../manifest.xml` 与载荷内清单为准）
- 上传状态：`0.2.2` 本地已准备（载荷、简介、更新说明与上传脚本已更新；VDF 已重建并通过 `--check zh` / `--check en` 校验），**尚未上传**，也尚未实机重测；条目已有的成功上传记录（见下方历史）属于此前 `0.2.0`
- 条目 ID：`3857751828`（已存在；由 2026-12-17 23:57:56 的首次上传创建，2026-12-18 00:00:45 因 SteamCMD `Timeout uploading manifest (size 1067)` 失败，同 ID 重试后 00:19:09 上传成功，清单 `ManifestID 7914135226687732545`；脚本固定更新此条目）
- 可见性：`2`（隐藏）
- 载荷目录：`上传内容/yuyuan.starting_inventory_box/`
- 封面：`上传内容/preview.png`（取自 `上传内容/初始箱子_霓虹封面.png` 霓虹封面；`preview_A/B/C.png` 为旧候选，保留未动）

| 语言 | 标题 | 更新说明 |
|---|---|---|
| 中文 | `初始箱子 v0.2.2｜把开局杂物先收好` | `冻结遮罩改为覆盖物品所占格子；开局负面特质的不可移除垃圾不再被收入箱子。` |
| English | `Starting Inventory Boxes v0.2.2 \| Keep Your Starter Haul in Check` | `Frozen tint now covers occupied grid cells; immovable trashed piles from negative starting perks are no longer boxed.` |

VDF 的 `description` 分别来自两份 BBCode 简介（中文/English），`title` 和 `changenote` 使用上表文案；这些内容都由 `生成上传VDF.py` 整份生成，不要手工修改 VDF。

## 条目现状与本次更新目标

- 失败证据：`E:\STEAMCMD\logs\workshop_log.txt` 记录 2026-12-17 23:57:56 `Create new workshop item ... : 3857751828 (OK)` 后开始上传，2026-12-18 00:00:45 报 `Upload workshop item 3857751828 failed (Timeout uploading manifest (size 1067))`；`E:\STEAMCMD\logs\console_log.txt` 记录同一时刻 `ERROR! Timeout uploading manifest (size 1067)`、`ERROR! Failed to update workshop item (Failure).`。载荷与 depot 构建日志显示 4 个载荷文件映射正确，失败点是 SteamCMD 上传清单超时。
- 重试与历史：同一 ID `3857751828` 于 2026-12-18 00:18:42 重新开始上传（`Upload starting for workshop item 3857751828`），00:19:08 `Uploaded new content (ManifestID 7914135226687732545)`，00:19:09 上传 `preview.png` 并 `Upload finished for workshop item 3857751828 : OK`；这次重试成功上传的是 v0.2.0，条目由此填充内容（历史记录）。脚本与两份 VDF 都指向该条目，之后的每次运行都是更新它，不再新建条目。
- v0.2.2 状态：本地已准备（本地载荷、封面、标题、简介、更新说明、VDF 与上传脚本已统一生成并通过校验），**尚未上传**，也未实机重测；此前的 v0.2.0 上传记录仅为历史，v0.2.1 从未上传。你本人手动运行 bat 后，本次上传会写入 v0.2.2 的载荷、封面、标题、简介和更新说明。
- 若 SteamCMD 仍报 `Timeout uploading manifest`，直接重试本脚本（同一语言、同一 ID）即可；不要改成其它 ID，也不要新建条目。
- 首次发布占位 `0` 已停用：`生成上传VDF.py` 的 `ITEM_ID` 和 `upload_ui.py` 的 `ITEM_ID` 都固定为 `3857751828`。

## 更新规则

1. **固定更新条目 `3857751828`**：不要改回占位 `0`，也不要猜测或换成其它 ID；否则 SteamCMD 会新建条目或更新错条目。
2. **校验强制 ID**：两个 bat 调用 `upload_ui.py`，由后者先运行生成器的 `--check zh` 与 `--check en`，再在 Python 内独立读取两份 VDF，要求 `appid` 都是 `4348910` 且 `publishedfileid` 严格等于常量 `ITEM_ID`（`3857751828`）。任一份缺失、格式不符、ID 不一致或 ID 不等于 `3857751828` 时，报「校验失败」且**不会启动 SteamCMD**。
3. **一次只运行一种语言**：`upload_zh.bat` 和 `upload_en.bat` 指向同一条目，只是标题、简介和更新说明的语言不同。不要同时运行两个 bat；切换语言会改写同一条目的标题、简介和更新说明。
4. **不要只更新一份 VDF**：两份 VDF 必须保持相同条目 ID；改 ID 时同时改生成器的 `ITEM_ID`、`upload_ui.py` 的 `ITEM_ID` 并重新生成两份 VDF，不要手改其中一份。当前阶段不需要改 ID。
5. **标题/简介/更新说明的修改**：改两份 BBCode 简介、版本号或 `JOBS` 里的标题/更新说明后，重新运行生成器并完成下方校验。移动整个仓库后也要重跑生成器，因为 VDF 中写的是生成时的绝对路径。
6. **隐藏发布**：`visibility = "2"`，条目更新后保持隐藏；是否公开由你在工坊后台决定。
7. **待审内容**：`生成上传VDF.py` 中的 `EXPECTED_VERSION`、`JOBS` 标题/更新说明、封面尺寸和载荷文件集合为当前硬校验；换版本时一并更新后再生成。

## 本人手动上传（只由你执行）

> AI 不代运行、不代登录、不执行 SteamCMD；bat 只在你本人双击或手动执行时工作。

1. 先按下一节完成本地校验；确认全部通过。
2. 双击 `upload_zh.bat`（上传中文 VDF）**或** `upload_en.bat`（上传英文 VDF），只选一个。脚本自己定位同目录的两份 VDF 与生成器，不需要手工改路径。
3. bat 只设置 UTF-8 代码页后调用 `py -3 -X utf8 upload_ui.py zh|en`。`upload_ui.py` 先用 Python 3 运行生成器的 `--check zh` 和 `--check en`，再在 Python 内独立读取两份 VDF，核对 `appid` 都是 `4348910`、`publishedfileid` 严格等于 `3857751828`，并通过 `%STEAMCMD_EXE%`（若设置）、`PATH` 或 `C:\STEAMCMD`…`Z:\STEAMCMD` 定位 `steamcmd.exe`。检查失败不会启动 SteamCMD。
4. 窗口以中文显示当前语言、AppID `4348910`、模组 ID、版本 `0.2.2`、可见性 `2`（隐藏）和所选 VDF；校验通过后显示：
   - 「将更新现有工坊条目 3857751828（该条目由首次上传创建，重试后已上传成功）。」
   - 「本次上传会写入载荷、封面、标题、简介和更新说明。」
   - 「若 SteamCMD 仍报 Timeout uploading manifest，直接重试本脚本即可，不要改成其它 ID 或新建条目。」
   - 「注意：一次只运行一种语言脚本，切换语言会改写同一条目的标题和简介。」

   随后用中文询问「请确认必要检查已通过并同意上传此 VDF？[Y/N]」：按 `Y` 继续，按 `N` 或直接关闭窗口即取消。
5. 账号名提示处**只输入 Steam 账号名**（不是密码；须以字母、数字或下划线开头，之后可含字母、数字、`. _ @ -`）；留空回车取消。密码与 Steam Guard 只在 SteamCMD 自己的提示中由你本人输入，bat 不读取、不记录、不传递密码。若 SteamCMD 要求额外确认或协议，也由你本人在 SteamCMD 窗口处理。
6. 确认后 bat 会在 SteamCMD 所在目录执行：

   ```text
   steamcmd.exe +login "<Steam账号名>" +workshop_build_item "<所选 VDF 的绝对路径>" +quit
   ```

   按 `Y` 后以及执行前会再次校验本地文件，避免窗口打开期间文件被改动。
7. 查看 SteamCMD 输出与工坊页面，确认条目 `3857751828` 是否已更新成功。
   - 若报 `Timeout uploading manifest`：直接用**同一脚本**重试（一次仍只运行一种语言），不要改成其它 ID，也不要新建条目。
   - 若上传失败或结果不明：先检查工坊条目 `3857751828` 的现状并保留现有 ID，不要用占位 `0` 或其他 ID 反复上传。
8. bat 会暂停显示 SteamCMD 退出码并原样返回（取消返回 `2`，校验失败返回 `1`）。退出码 `0` 且 SteamCMD 输出显示成功前，不要认为上传已完成。

## 本地校验（不上传）

在本目录打开终端（PowerShell 或 cmd），执行：

```powershell
py -3 -X utf8 .\生成上传VDF.py
py -3 -X utf8 .\生成上传VDF.py --check zh
py -3 -X utf8 .\生成上传VDF.py --check en
```

- 第一条：校验载荷与封面后，重新生成 `upload_zh.vdf` 和 `upload_en.vdf`。
- 后两条：只读校验对应语言的现有 VDF，不改写任何文件；文件与当前源或目标 ID 不符时非零退出。
- 生成器会校验：
  - 载荷目录文件集合恰好为上述 4 个文件，且每个文件与 `../artifacts/current/` 中同名文件逐字节一致；`manifest.xml` 与模组根清单一致；清单 ID、`ModVersion`（`0.2.2`）和 Assembly（`StartingInventoryBox.dll`）正确；
  - 中文/英文 BBCode 简介以 `[h1]` 开头且标题含 `v0.2.2`；
  - 封面 `上传内容/preview.png` 为有效 PNG，尺寸 1280×720（安装了 Pillow 时还会完整解码并显示色彩模式）；
  - 回读生成后的 VDF：根节点 `workshopitem`，`description` 与简介源逐字一致，`appid`、`publishedfileid`（必须等于 `ITEM_ID` = `3857751828`）、`visibility`、`title`、`changenote` 与目标一致。
- 本地校验命令和 bat 的校验阶段都不运行 SteamCMD，也不会上传。
- 说明：0.2.2 的冻结遮罩改为逐格绘制，开局垃圾堆排除等实现细节见 `../README.md` 与 `../docs/changelog/更新记录_v0.2.2.md`。

## 关于路径、编码与生成器定位

- VDF 中的 `contentfolder` 和 `previewfile` 由 `生成上传VDF.py` 按自身所在目录推导，不写死盘符；移动仓库后重跑一次生成器即可刷新。
- `upload_zh.bat` / `upload_en.bat` 是**纯 ASCII + CRLF** 的 7 行薄包装（253 字节），只做 `chcp 65001 >nul` 并调用同目录 `upload_ui.py zh|en`；中文提示、校验和上传逻辑全部在 UTF-8（无 BOM）的 `upload_ui.py` 内。旧版把中文 `echo` 写在 bat 中，在起始代码页 CP936 的新控制台里会被 cmd 的批处理解析器拆错行，报 `'…' is not recognized as an internal or external command`；`chcp 65001` 不能保证同文件后续中文行被正确解析。
- `upload_ui.py` 通过 `生成上传VDF.py` 内的 `workshop-vdf-generator` 标记在同目录 `*.py` 中定位生成器，因此不写死中文文件名；同目录中带该标记的脚本必须恰好一个（`upload_ui.py` 将标记拆开拼接、`make_preview.py` 不含该标记），出现零个或多个时按校验失败处理。
- SteamCMD 查找顺序：`%STEAMCMD_EXE%`（若设置）→ `PATH` 中的 `steamcmd.exe` → `C:\STEAMCMD\steamcmd.exe` … `Z:\STEAMCMD\steamcmd.exe`。找不到时脚本停止并提示设置 `STEAMCMD_EXE`。
