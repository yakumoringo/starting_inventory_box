# 初始箱子（starting inventory box）

> 新建存档时把开局赠送的初始物品自动收进两个专属箱子，给主库存腾出空间；箱内物品在取出前处于冻结状态。

> 项目规则、目录约定与本地校验边界见 [AGENTS.md](AGENTS.md)。

## 基本信息

| 项 | 内容 |
|---|---|
| 模组 ID | `yuyuan.starting_inventory_box` |
| 显示名称 | 初始箱子（starting inventory box） |
| 版本 | 0.2.2 |
| 适用游戏版本 | 0.46D |
| 作者 | 芋圆（yuyuan） |

## 功能说明

- **仅对新建存档生效**：新建存档时挂在 `PlayerStore.InitialSave` 前缀，在场景套件、跳过开场与新游戏特长等初始物品发放完毕、写入第一份存档前，扫描**四个顶层库存**——主库存、后柜台、前柜台、展示柜——把物品归箱；非新建存档不拦截物品、不生成箱子。
- **按类型分箱**：按游戏自身的物品类型 `MACHINE` 区分——机器放进「机器初始箱子」（`starting_inventory_box_machines`），其余物品放进「物品初始箱子」（`starting_inventory_box_items`）。某类没有物品时不生成对应箱子。
- **主库存已满处理（0.2.1）**：已放入主库存的已有箱子保持原流程，直接把对应物品装入箱内；若最终为空，空箱会被销毁，对应物品原样留在起始库存。尚未放置的新箱改为「先预填、再放置」：
  - **预填**：先把该类别仍在主库存里的整叠物品搬进尚未放置的新箱网格（不拆分、不合并堆叠），为 2×2 新箱腾出主库存空间。预填期间箱子网格临时挂上 `STARTING_BOX_FILLING_TAG` 并临时放行插入，预填结束即摘除标签、恢复插入锁。
  - **放置与冻结**：预填完成后统一尝试把新箱放入主库存；全部放好后，预填物品立即冻结并登记为已捕获，再按原流程装入其余物品。
  - **整笔回滚**：任一新箱仍放不进主库存时，移出已放入主库存的新箱，并把预填物品按移动前保存的原始 `GridShape` 快照整叠搬回主库存原位；只有确认箱内已空且不挂在任何库存上才销毁新箱。回滚后不登记捕获，下一帧继续重试。
- **延迟赠品捕获窗口**：`InitialSave` 之后开启 **900 帧**捕获窗口（从拦截后第一个 `Update` 帧起按帧计数，主线程长时间卡顿不消耗窗口），每帧重扫四个顶层库存，把之后到账的赠品（如 `InitialSave` Postfix 或协程延迟发放的 StrangeTraits 书籍、StationEconomy 平板/指南）补收进对应箱子；缺少对应类别箱子时按需创建。商店日 1 卷帘门打开后主窗口立即关闭，只保留 **30 帧**补扫窗口，捕获开门时同步发放的物品。玩家一旦开始拖拽任意物品（`ItemMouseDragHandler.current.IsDraggingItem`）或从初始箱子取出物品，全部捕获窗口立即关闭。
- **不重复抓取**：已捕获物品按会话记录，关闭捕获窗口后该集合仍保留，玩家从箱子取出后不会被后续扫描再次抓回；移出物品保持解冻。只处理四个顶层库存的顶层物品，固定槽位的档案、磁带、指南以及世界物体不参与。
- **开局不可移除垃圾不入箱（0.2.2）**：原版中性负面特质 `hoarder`（`StartingPerk.Hoarder`，id `hoarder`，cost 0，NEUTRAL）会在 `StartingPerkContent.HandleNewGamePerkBeforeItems` 中经 `DebrisHelper.PlaceHoarderPiles()` 向主库存生成 `debris_pile1/2/3`，早于 `AddStartingItem`；这些垃圾堆带 `DEBRIS_PILE_TAG` 与 `IMPORTANT_TAG`，`mayInventoryRemoveItemFunc=false`，`DebrisHelper.IsDebris(item)` 可识别。第三方模组 `UpperLevels` 的 `ul_clutter` 也复用 `IsHoarder` 并触发同样的垃圾堆，因此按**物品标签**（`DEBRIS_PILE_TAG` / `DebrisHelper.IsDebris(item)`）排除，而不是按特质名。候选收集阶段即跳过这些物品，并在 `FillIntoBox` / `PrefillPendingBox` 中再次防御性排除。初始箱子搬运用的是 `GraphUtils` / `Expel` / `UncheckedAccept`，会绕过 `MayRemove`，所以必须在入箱前显式排除。垃圾堆留在原库存，不冻结、不登记为已捕获。
- **旧存档不迁移（0.2.2）**：0.2.1 已经收进箱内的垃圾堆不会自动移出，仍按原冻结逻辑处理。

## 箱子特性

- **外观**：两个箱子各占 **2×2 格**，均为 32×32 像素贴图。「物品初始箱子」贴图由 `assets/物品初始箱子.png` 派生；「机器初始箱子」贴图中心绘有像素风齿轮。
- **容量**：按创建时玩家主库存栏的实际形状计算——宽 = 主库存宽，高 = 主库存高 × 倍率（`capacity_multiplier`，默认 2，范围 1–4）。默认 24×10 → 24×20（480 格）；极简模式 20×10 → 20×20（400 格）；苦行模式 16×10 → 16×20（320 格）。
- **容量随箱子存档**：每个箱子的内部宽高写入物品标签（`STARTING_BOX_INV_WIDTH_INT` / `STARTING_BOX_INV_HEIGHT_INT`），读档时扫描商店全部库存（含隐藏/后台/嵌套库存）中的箱子并按存档时的尺寸还原。修改 `capacity_multiplier` 只影响之后新建存档生成的箱子，已有箱子读档后仍保持各自记录的尺寸。
- **只出不进**：内部网格启用插入锁（`overrideLockInsert = true`）并逐网格拒绝新增物品（仅填箱期间临时放行），同时带 `NO_HOPPER_INVENTORY_TAG`。普通拖入、堆叠、整理/自动排列和漏斗都无法把物品放回，只能取出。
- **取空自毁**：取走箱内最后一件物品后，箱子在下一帧（物品移除回调之外）自动销毁；成功读档时扫描到的空箱子也会排入同一延迟销毁队列，覆盖「移除最后一件物品的同一帧就存档、销毁帧尚未到达」后重新读档的情形。
- **重要物品**：箱子带重要物品标记，不会被随机盗窃或典当；另带容器标签与储物类型，价值为 0。

## 冻结状态（0.2.0 新增；0.2.2 更新遮罩）

- **入箱即冻结**：所有放入箱子的物品/机器——包括延迟捕获的物品，以及读取已有存档时箱内已有的物品——递归获得标签 `STARTING_BOX_FROZEN_TAG`（作用到自身与全部后代，如机器/容器内嵌套的物品）。
- **冻结期间不参与游戏运算**：物品的 5 个周期回调（`onOneSecondItemFunc`、`onCycleEndEarlySlotItemFunc`、`onCycleEndSlotItemFunc`、`onCycleEndLateSlotItemFunc`、`onTurnEndSlotItemFunc`）被包装并跳过；直接遍历的夜间/资格流程也同步跳过：赃物热度衰减、使用次数恢复（`UseCountHelper.OnNight` 重写，准备阶段失败回退原版、单物品异常隔离）、冰箱冷温与特性过期、夜宵热量、典当/盗窃/随机物品、化学环境温度与温度反应；夜间清前台（`ClearFrontInv`）只保留初始箱子本身（实例或前台库存为空时交回原版），其余物品（含其他冻结物品）按原版销毁。
- **回调快照与容器兼容**：`FreezeService` 的原始回调快照在停用/启用间保留（不重置弱表），仅在首次冻结时捕获原始委托，重复冻结不会叠加包装；只包装冻结物品的回调，未冻结的液体容器保留原版 `ChemicalHelper.containerTempTick` 委托身份与空容器优化，冻结容器由包装器跳过，解冻时还原原始委托。
- **取出解冻**：物品从箱子取出时递归解冻——摘除冻结标签并还原原始回调，恢复正常参与游戏运算。
- **天蓝色遮罩（0.2.2 改为逐格覆盖）**：冻结物品/机器显示天蓝色半透明遮罩（RGB 0.53/0.81/0.92，即 `#87CEEB`，alpha 0.42 并随宿主图层透明度）。0.2.2 起不再使用 `background` / `fakeBackground` 下的旧 sprite 剪影子节点，而是仿照创意工坊模组 `3849030580` 的 `dogface.stolen_item_tint` v1.1.0（`StolenGridGraphic.cs`）实现自定义 `MaskableGraphic` `FrozenGridGraphic`：作为 `GameItemElement.rotator`（或拖拽时的 `fakeRotator`）下的第一个子节点放在贴图之后，左上角锚定，`sizeDelta` 为 `shape.width/height × UISettings.current.gridSize`；`OnPopulateMesh` 针对 `modifiedShape` 中每个被占用的格子分别绘制实心四边形（每格内缩 1px 留缝），因此 2×2 与不规则形状都能完整覆盖；拖拽幽灵跟随 fake rotator。不新增贴图资源；只在箱子网格中针对冻结物品显示，调试菜单中不显示。

## 提示框

- **新建存档冻结说明**：新建存档拦截结束时排入原版确认框，单按钮「知道了」，说明箱内物品/机器已冻结、取出前不参与游戏运算且以天蓝色遮罩标示。
- **老存档提示**：读取已有存档时弹出一次原版确认框（「不再提醒」/「知道了」）；「不再提醒」会在模组数据目录写入 `notice.txt`（`dont_remind=1`），之后不再弹出。
- 两类提示共用原版 `GenericConfirmationUIManager` 与同一队列，按帧计时（2 帧延迟、600 等待帧超时，60fps 约 10 秒），主线程长时间冻结不会提前耗尽超时；有别的确认框打开时等待，回到主菜单则取消。
- 老存档提示正文：「当前存档不是新建存档：初始箱子模组不会拦截初始物品，也不会生成「机器初始箱子」和「物品初始箱子」。」

## 老存档行为

读取已有存档时，模组通过原版读档成功终点事件 `ModHook.OnGameLoadedLate` 生效（仅在成功读档时触发）：扫描商店全部物品（含隐藏、后台与嵌套库存）及隐藏暂存区等根容器，按箱子物品上的宽高标签还原内部网格，并把箱内已有物品补冻结。非新建存档**不会**重新拦截或补收箱外的遗漏物品，也不会生成新箱子。

## 已知限制

- 原版 `CurrentConverterHelper.UpdateServiceCost` 尚未补丁（需写私有静态字段），冻结的电流转换机器仍可能被计入夜间转换器维护费。
- 第三方模组若绕开原版链路、用自己的循环改动物品，可能不受冻结保护。
- 冻结物品仍计入原版的总重量/总价值等汇总显示。
- 0.2.1 旧存档中已经入箱的垃圾堆不会迁出（不迁移旧存档）；只有 0.2.2 及之后新建档的收集会排除它们。
- 箱子仍需要主库存中有 2×2 连续空位；若放置失败，沿用 0.2.1 的整笔回滚与下一帧重试。

## 配置

配置分组「初始箱子」下新增一项：

| 配置键 | 说明 | 默认值 | 范围 |
|---|---|---|---|
| `capacity_multiplier` | 箱子内部容量倍率（高 = 主库存栏高度 × 倍率，宽同主库存栏） | 2 | 1–4 |

仅影响之后新建存档生成的箱子；已有箱子按自身标签记录的尺寸还原。

## 注意事项

- **箱内还有物品时不要停用/卸载模组**：缺少模组后，存档里的箱子物品会被当作哑物品处理，箱内物品会丢失。请仅在两个箱子都取空后再停用。
- **0.1.0 旧存档**：读档时箱内已有物品会补冻结，但 0.1.0 遗留在箱外的物品不会补收（非新建存档不拦截）；如需归箱请新开存档。
- **实机与发布状态**：0.2.0 已由用户实机游玩验证（用户当时反馈主库存已满时仍有初始物品漏收，0.2.1 修复该问题）。0.2.1 与 0.2.2 均尚待实机重测，本文档不宣称已通过。0.2.0 已于 2026-12-18 上传到已有 Steam 创意工坊条目 `3857751828`（`ManifestID 7914135226687732545`）；0.2.1 从未上传；0.2.2 已在本地准备（载荷、简介、更新说明与上传脚本），尚未上传。

## 文件构成

- `manifest.xml`：模组清单（ID、名称、版本 0.2.2、适用版本 0.46D、程序集）。
- `src/`：`StartingInventoryBox.csproj` 与 9 个 C# 源文件：`ModEntry.cs`、`BoxConfig.cs`、`BoxItems.cs`、`Patches.cs`、`LoadNotice.cs`、`FreezeService.cs`、`FreezeNightPatches.cs`、`FreezeMiscPatches.cs`、`FrozenOverlay.cs`。
- `assets/`：素材源图与 `处理贴图.py`（仅制作贴图用，游戏运行不加载）。
- `tools/`：创意工坊上传脚本、简介源、载荷与预览，说明见 `tools/README-上传说明.md`。
- `artifacts/current/`：当前发布副本（`StartingInventoryBox.dll`、`manifest.xml` 与 `Textures/Items/` 下两张物品贴图）。
- `artifacts/versions/`：历史版本存档（v0.2.0、v0.2.1）。
- `docs/changelog/`：版本更新记录（0.1.0、0.2.0、0.2.1、0.2.2）；`docs/notes/` 为设计笔记，`docs/archive/` 仅存历史、不构成现行规则，`docs/agents/` 为仓库协作说明。

### 本地构建与校验

以下命令在仓库根目录执行；`ManagedDir` 必传，指向本机游戏安装的 `Probably Stolen_Data\Managed` 目录。

```powershell
dotnet build .\src\StartingInventoryBox.csproj -c Release -p:ManagedDir="E:\SteamLibrary\steamapps\common\Probably Stolen\Probably Stolen_Data\Managed"
python -m py_compile .\tools\生成上传VDF.py .\tools\make_preview.py .\tools\upload_ui.py .\assets\处理贴图.py
python -X utf8 .\tools\生成上传VDF.py
python -X utf8 .\tools\生成上传VDF.py --check zh
python -X utf8 .\tools\生成上传VDF.py --check en
```

`src/bin/`、`src/obj/`、`__pycache__/`、`*.py[cod]` 与生成的两份本地 VDF 不入库。允许上述本地 Release 构建、生成本地 VDF、`--check zh` / `--check en` 只读校验与 Python 语法检查。不要运行 `tools/upload_zh.bat`、`tools/upload_en.bat`、`tools/upload_ui.py` 或 SteamCMD，不要上传创意工坊；部署到游戏与实机验证需另行授权。

## 验证状态

- 0.2.0 已由用户实机游玩验证（用户反馈主库存已满时仍有初始物品漏收）；0.2.1 修复该问题，仅完成 Release 构建与代码审查；0.2.2 修复冻结遮罩覆盖范围与开局垃圾堆入箱问题，状态见 `docs/changelog/更新记录_v0.2.2.md`；已通过 gptech/gpt-6.3-astra 的 tools=none 单步静态审查（PASS；静态结论，未实机验证）。0.2.1 与 0.2.2 均尚未实机重测。
- 上述功能行为按实现记录与静态分析整理，未逐项单独确认；0.2.2 的逐格遮罩与垃圾堆排除未实机验证，0.2.1 的主库存已满修复也尚待实机验证。
- 0.2.0 已于 2026-12-18 上传至已有 Steam 创意工坊条目 `3857751828`（`ManifestID 7914135226687732545`）；0.2.1 从未上传；0.2.2 的本地载荷、文档与上传脚本已准备，尚未上传，本文档不宣称已上传。

## 许可

本仓库采用 [MIT License](LICENSE) 许可。
