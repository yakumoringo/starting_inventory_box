## 初始箱子项目规则

本仓库是模组的唯一维护真源，现行项目规则以本文件为入口。原父工作区的 `[模组]初始箱子` 只作只读冻结快照，不再从这里维护。

### 上传与本地验证边界

- 未经用户明确授权，不得上传 Steam 创意工坊；不得运行 `tools/upload_zh.bat`、`tools/upload_en.bat`、`tools/upload_ui.py` 或 SteamCMD。
- 允许本地 Release 构建、生成器在本机生成被忽略的 VDF、`--check zh` / `--check en` 只读校验与 Python 语法检查；命令见 README。
- 部署到游戏 `Mods` 目录与实机验证需用户另行授权。不要改动旧目录。

## Agent skills

### Issue tracker

GitHub Issues in `yakumoringo/starting_inventory_box`, managed with the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

The five canonical triage roles map 1:1 to the same GitHub label names. See `docs/agents/triage-labels.md`.

### Domain docs

`single-context`: one root `GLOSSARY.md` and `docs/adr/`. See `docs/agents/domain.md`.
