using System;
using System.Collections.Generic;
using UnityEngine;

namespace StartingInventoryBox
{
    // 两个初始箱子的物品工厂、新建存档拦截分发、取空自动消失。
    // 关键依据（反编译 decomp_vanilla/asm/Assembly-CSharp.decompiled.cs）：
    // - 新建存档流程：247751-247758（StartNewGame → … → AddStartingItem → … → InitialSave）
    // - InitialSave 只在新存档分支调用：121773-121788（调用点 247758）
    // - 读取存档走 LoadGame：121902-122026（调用点 247745），成功读档末尾触发
    //   ModHook.OnGameLoadedLate（122025；事件声明 261316，触发实现 261578-261581）
    // - 模组物品贴图从 <模组>/Textures/Items/*.png 载入（16px/格、Point 过滤）：263792-263840
    // - SetSpriteAndShapeFromMod 按贴图尺寸推导占格，再显式改 2×2：226083-226114
    // - 读档按 identifier 经 DirectoryMaster.Item 重建物品：255310-255406
    internal static class StartingBoxes
    {
        internal const string ItemBoxId = "starting_inventory_box_items";
        internal const string MachineBoxId = "starting_inventory_box_machines";
        internal const string ItemBoxSprite = "starting_inventory_box_items";
        internal const string MachineBoxSprite = "starting_inventory_box_machines";

        // 玩家主库存栏默认 24×10（Assembly-CSharp.decompiled.cs:247619-247620），作为拿不到当前库存形状时的兜底。
        // 正常路径按当前玩家主库存形状动态算面积：width = 形状宽，height = 形状高 × 倍率，
        // 这样 Minimalist/Ascetic（20×10 / 16×10，248953-248959）也能拿到真正的 2 倍容量；
        // 实际宽高会写进物品持久标签，读档时按标签还原（存档只存物品坐标，不存容器网格尺寸）。
        private const int BasePlayerInvWidth = 24;
        private const int BasePlayerInvHeight = 10;
        private const int BoxShapeWidth = 2;
        private const int BoxShapeHeight = 2;

        // 填箱期间临时打开的网格标签：只有带这个标签的箱子网格才允许插入，
        // 不依赖全局开关，避免同帧其它容器被意外放行（门禁顺序见 221796-221826）。
        private const string FillingTag = "STARTING_BOX_FILLING_TAG";

        // 箱子内部网格宽高随物品状态一起存档（SaveItemNode.itemState 取自 state：255213），
        // 读档时工厂重建完再按这两个标签改回存档时的形状（存档不存容器网格：255066-255100）。
        private const string WidthTag = "STARTING_BOX_INV_WIDTH_INT";
        private const string HeightTag = "STARTING_BOX_INV_HEIGHT_INT";

        private const string ItemBoxName = "物品初始箱子";
        private const string MachineBoxName = "机器初始箱子";
        private const string ItemBoxDescription = "新建存档时获得的初始物品（非机器类）都收在这里。物品只能取出，不能放回；取空后箱子会自动消失。";
        private const string MachineBoxDescription = "新建存档时获得的初始机器都收在这里。物品只能取出，不能放回；取空后箱子会自动消失。";

        // 新建存档后的捕获窗口（帧计数，不用墙钟）：
        // 实测 InitialSave 之后主线程可能卡顿 128 秒，墙钟窗口会提前过期，帧计数在卡顿期间不前进，
        // 恢复后的首帧仍在窗口内，能扫到卡顿期间发给主库存/柜台/展示柜的延迟物品。
        // 主窗口在商店日 1 卷帘门打开时立即关闭（_shutterOpened=true），只保留随后 30 帧的补扫窗口，
        // 用于捕获模组在开门时发放的物品（ModHook.OnShutterOpenedLate：
        // 调用点 170067，事件声明 261320，触发实现 261588-261590）。
        // 玩家一旦开始拖拽物品或从初始箱子取出物品，也立即关闭全部捕获窗口（CloseCaptureWindows）。
        private const int CaptureWindowFrames = 900;
        private const int ShutterSweepFrames = 30;

        // Expel 的回调里不能同步销毁箱子：Expel 还在执行移除后的清理（221755-221788），
        // 而 GameItemElement.Destroy 会再次触发父库存 Expel（229457-229480）。
        // 因此回调只登记，由 NoticeRunner 每帧在回调栈外调用 TickDeferredDestroy 执行销毁。
        private static readonly List<GameItem> _deferredDestroy = new List<GameItem>();

        // 新建存档会话状态：_captured 跨帧保留，保证同一物品只拦一次；
        // 玩家在窗口内主动取出的物品也留在集合里，不会被后续扫描再次抓回箱子。
        private static readonly HashSet<GameItem> _captured = new HashSet<GameItem>();
        private static bool _newGameSession;
        private static bool _shutterOpened;
        private static int _captureFirstFrame = -1;
        private static int _shutterSweepUntilFrame = -1;

        internal static void Reset()
        {
            _deferredDestroy.Clear();
            ClearCaptureState();
        }

        private static void ClearCaptureState()
        {
            _newGameSession = false;
            _captured.Clear();
            _shutterOpened = false;
            _captureFirstFrame = -1;
            _shutterSweepUntilFrame = -1;
        }

        // 关闭新建存档捕获窗口：卷帘门已开、玩家开始拖拽或从初始箱子取出物品后，
        // 不再继续扫描新物品入箱；_captured 保留到会话结束，已捕获物品不会被重复处理。
        private static void CloseCaptureWindows()
        {
            _shutterOpened = true;
            _shutterSweepUntilFrame = -1;
            _captureFirstFrame = -1;
        }

        internal static bool IsStartingBox(GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.identifier))
            {
                return false;
            }
            return item.identifier == ItemBoxId || item.identifier == MachineBoxId;
        }

        // 排除原版负特质「囤积者」生成的三堆不可移动残骸：只认游戏自己的 DEBRIS_PILE_TAG。
        // DebrisHelper.IsDebris 即 item != null && item.IsTag("DEBRIS_PILE_TAG")（DCS 44088-44091），
        // 三堆由 DebrisHelper.PlaceHoarderPiles 创建（DCS 44268-44313），带 IMPORTANT_TAG +
        // DEBRIS_PILE_TAG 且 mayInventoryRemoveItemFunc 恒为 false（DCS 44076-44086）。
        // 不按 identifier 或 mayInventoryRemoveItemFunc 排除，避免误伤可移动容器、工具与机器。
        internal static bool IsExcludedFromBox(GameItem item)
        {
            return item == null || item.IsTag("DEBRIS_PILE_TAG");
        }

        // 注册到模组物品目录：DirectoryMaster.Item(identifier) 在新建与读档时都会走这里。
        internal static void RegisterFactories(ModItemDirectory directory)
        {
            if (directory == null)
            {
                return;
            }
            try
            {
                if (!DirectoryMaster.Has<GameItem>(ItemBoxId))
                {
                    directory.Add(ItemBoxId, () => CreateBox(ItemBoxId, ItemBoxSprite, ItemBoxName, ItemBoxDescription));
                }
                if (!DirectoryMaster.Has<GameItem>(MachineBoxId))
                {
                    directory.Add(MachineBoxId, () => CreateBox(MachineBoxId, MachineBoxSprite, MachineBoxName, MachineBoxDescription));
                }
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("register factories failed: " + e);
            }
        }

        // 补注册：Harmony 的 InitDirectory Postfix 可能早于 OnEnable，若当时模组未激活导致工厂没挂上，
        // 在 OnEnable 里对现有目录再补一次；两个 ID 都已存在则直接跳过。
        internal static void EnsureRegistered()
        {
            try
            {
                if (DirectoryMaster.Has<GameItem>(ItemBoxId) && DirectoryMaster.Has<GameItem>(MachineBoxId))
                {
                    return;
                }
                ModItemDirectory directory = UnityEngine.Object.FindObjectOfType<ModItemDirectory>();
                if (directory == null)
                {
                    return;
                }
                RegisterFactories(directory);
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("ensure registered failed: " + e);
            }
        }

        // 工厂：新建存档与读档重建共用。网格尺寸优先取当前玩家主库存形状，并把实际宽高写进物品标签。
        private static GameItem CreateBox(string identifier, string spriteKey, string displayName, string description)
        {
            GameItem box = ItemDirectory.CreateEmptyItem(identifier);
            box.identifier = identifier;
            box.name = displayName;
            box.shortDescription = description;
            box.flavorText = "";
            box.unitValue = 0L;

            // 重要物品（不被随机盗窃/典当）；容器标签让箱子不进背包；储物类型便于游戏识别。
            box.EnableTag("IMPORTANT_TAG");
            box.EnableTag("CONTAINER_TAG");
            box.SetGameItemType("STORAGE");
            ContainerHelper.AddContainerTooltipTag(box);

            // 贴图来自本模组 Textures/Items/<spriteKey>.png（32×32 = 2×2 格），再显式锁死 2×2 占格。
            box.SetSpriteAndShapeFromMod(StartingInventoryBoxMod.ModId, spriteKey);
            box.SetShape(new GridShapeBuilder(BoxShapeWidth, BoxShapeHeight).SetDataFill(BoxShapeWidth, BoxShapeHeight, 1).Build());

            int multiplier = StartingBoxConfig.CapacityMultiplier;
            int width = BasePlayerInvWidth;
            int height = BasePlayerInvHeight * multiplier;
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry != null && entry.invElement != null && entry.invElement.inventoryShape != null)
            {
                width = entry.invElement.inventoryShape.width;
                height = Math.Max(1, entry.invElement.inventoryShape.height * multiplier);
            }
            // 宽高标签写进 state（随存档保存）；ModifyTag 内部会 ValidateShapeState 同步到 modifiedState
            // （同一份 state 另存：227204、255213；读档时 state/modifiedState 都由存档恢复：255318-255319）。
            box.ModifyTag(WidthTag, (TagState tag) => tag.Enable().SetInt(width));
            box.ModifyTag(HeightTag, (TagState tag) => tag.Enable().SetInt(height));

            PixelWindow window;
            GameInventory inventory;
            (window, inventory) = DirectoryUtils.CreateInventoryWindow(width, height);
            GameGridInventory grid = inventory as GameGridInventory;
            if (grid == null)
            {
                StartingBoxLog.Error("box inventory window is not a grid: " + identifier);
                box.Destroy();
                return null;
            }

            // 只出不进 + 防整理绕过：
            // - 整理/排序前的 MaySort 会检查 inventory.IsInsertLocked()（55869-55921），
            //   整理提交会先清空再 UncheckedAccept 放回（56117-56136），不锁会被整回背包再塞回来。
            // - overrideLockInsert 字段与 IsInsertLocked 判定见 222959、223223-223230；
            //   MayHaveValidInventorySlot 先判锁再判 mayInventoryAddItemFunc（221796-221826），
            //   所以填箱期间必须同时把锁置 false。
            // - mayInventoryAddItemFunc 只在填箱期间由 FillingTag 临时放行，正常游戏全程拒绝。
            // - 漏斗仍被 NO_HOPPER_INVENTORY_TAG 挡住（HopperHelper.MayBypassGridRules: 49814-49825）。
            grid.EnableTag("NO_HOPPER_INVENTORY_TAG");
            grid.mayInventoryAddItemFunc = (GameItem item, GameInventory owner) => grid.IsTag(FillingTag);
            grid.overrideLockInsert = true;

            box.SetContentWindow(window);
            AttachAutoDestroy(box, grid);
            return box;
        }

        // 取空自动消失：最后一个物品离开容器网格时只排队，不在这里直接 Destroy。
        // Expel 的移除后回调点见 Assembly-CSharp.decompiled.cs:221759-221786；
        // 同步 Destroy 会重入父库存 Expel（229457-229480）并打断正在进行的移除流程。
        // 同时挂入箱冻结/出箱解冻：用 Delegate.Combine 追加，避免覆盖其它已挂的回调。
        private static void AttachAutoDestroy(GameItem box, GameGridInventory grid)
        {
            // 入箱即冻结：读档时游戏用 UncheckedAccept 把子物品放回箱子（255387-255397），
            // 会触发 onSlotAddItemEndFunc，因此读档内容也会自动冻结；OnGameLoadedLate 再扫一遍兜底。
            Action<GameItem, GameInventory, SlotMarker> addHandler = (GameItem added, GameInventory owner, SlotMarker slot) =>
            {
                if (added == null)
                {
                    return;
                }
                try
                {
                    FreezeService.FreezeTree(added);
                }
                catch (Exception e)
                {
                    StartingBoxLog.Error("freeze added item failed: " + e);
                }
            };
            grid.onSlotAddItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(grid.onSlotAddItemEndFunc, addHandler);

            // 出箱解冻：先恢复被取出物品（FreezeService 会移除冻结标签并还原回调），
            // 再做原有的取空判定；解冻失败也不能拖累空箱清理。
            Action<GameItem, GameInventory, SlotMarker> removeHandler = (GameItem removed, GameInventory owner, SlotMarker slot) =>
            {
                if (removed != null)
                {
                    // 只有从已放置的箱子取出物品才算玩家开始交互；预填后回滚是从尚未放置的箱子里移回主库存，
                    // 不能因此关闭捕获窗口。解冻则无论箱子是否已放置都要做。
                    if (box != null && box.parentInventory != null)
                    {
                        CloseCaptureWindows();
                    }
                    try
                    {
                        FreezeService.UnfreezeTree(removed);
                    }
                    catch (Exception e)
                    {
                        StartingBoxLog.Error("unfreeze removed item failed: " + e);
                    }
                }
                try
                {
                    if (box == null || grid.childItems.Count > 0)
                    {
                        return;
                    }
                    // 尚未进入任何库存时（读档解码/构造中）不排队，避免把正在重建的箱子拆掉。
                    if (box.parentInventory == null)
                    {
                        return;
                    }
                    if (!_deferredDestroy.Contains(box))
                    {
                        _deferredDestroy.Add(box);
                    }
                }
                catch (Exception e)
                {
                    StartingBoxLog.Error("auto destroy defer failed: " + e);
                }
            };
            grid.onSlotRemoveItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(grid.onSlotRemoveItemEndFunc, removeHandler);
        }

        // 每帧由 NoticeRunner 调用：在 Expel 回调之外的帧边界执行延迟销毁。
        // 先取快照并清空队列，避免销毁流程中的回调再次入队导致本轮重复处理；
        // 真正销毁前再核对一遍：盒子未销毁、网格已空、仍挂在某个父库存上才动手。
        internal static void TickDeferredDestroy()
        {
            if (_deferredDestroy.Count == 0)
            {
                return;
            }
            List<GameItem> pending = new List<GameItem>(_deferredDestroy);
            _deferredDestroy.Clear();
            foreach (GameItem box in pending)
            {
                try
                {
                    if (box == null)
                    {
                        continue;
                    }
                    GameItemElement element = box as GameItemElement;
                    if (element != null && element.IsDestroyed())
                    {
                        continue;
                    }
                    GameGridInventory grid = box.contentWindow != null ? box.contentWindow.child as GameGridInventory : null;
                    if (grid == null || grid.childItems.Count > 0 || box.parentInventory == null)
                    {
                        continue;
                    }
                    box.Destroy();
                }
                catch (Exception e)
                {
                    StartingBoxLog.Error("deferred auto destroy failed: " + e);
                }
            }
        }

        // 读档成功终点事件处理：订阅 ModHook.OnGameLoadedLate（PlayerStore.LoadGame 末尾触发，
        // Assembly-CSharp.decompiled.cs:122025；存档文件缺失时 121906-121911 提前返回不会触发）。
        // 此时所有库存已解码完毕：按箱子标签还原容器网格，再兜底冻结箱内物品，最后登记一次读档提示
        // （真正弹框由 NoticeRunner 等 UI 就绪后再做）。成功读档同时结束新建存档的捕获窗口。
        internal static void OnGameLoadedLate()
        {
            if (!StartingInventoryBoxMod.Active)
            {
                return;
            }
            try
            {
                RestoreLoadedBoxGeometry();
                FreezeLoadedBoxContents();
                StartingBoxNotice.OnOldSaveLoaded();
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("game loaded late handler failed: " + e);
            }
            finally
            {
                ClearCaptureState();
            }
        }

        // 读档后按物品上的持久宽高标签还原箱子网格（存档不保存容器网格形状：255066-255100；
        // 读档时工厂先按当前玩家库存重建：255316，子物品再 UncheckedAccept 放回：255387-255397）。
        // 根遍历覆盖读档会解码的全部库存：
        // - EmporiumEntry.GetAllItems()（248761-248776）递归收集 invElement、backInvinvElement、
        //   frontInvinvElement、docInvElement、showcaseElement、trashInvElement、hiddenElement、
        //   afterhourWindow、vendingFountainElement、vendingMachineElement；
        // - HiddenStashHelper.GetParkedItems()（49513-49521），读档 allItems 会额外并上它（121974-121975）；
        // - stashHolderElement、hirelingInv、soldElement 不在 GetAllItems 里，但读档会解码它们
        //   （hirelingInv / soldElement：121954-121955；stashHolderElement：121960），要单独扫顶层子物品。
        // 空箱补登记：玩家取空最后一个物品与存档同帧发生时，TickDeferredDestroy 来不及跑，
        // 存档里会留下空箱；读档重建时不会再有移除事件，因此这里把已挂到父库存的空箱重新排队销毁。
        // 读档后改形是安全的：SetShape 只替换 inventoryShape 并调用 Validate（221192-221196），
        // GameGridInventory.Validate 只重算像素尺寸/背景并调用 item.Validate（221249-221266），
        // GameItemElement.Validate 只做渲染/选中层更新（228632-228635），不会驱逐物品；
        // 存档里的物品坐标本就在标签宽高范围内。
        internal static void RestoreLoadedBoxGeometry()
        {
            if (!StartingInventoryBoxMod.Active)
            {
                return;
            }
            try
            {
                EmporiumEntry entry = EmporiumEntry.Instance;
                if (entry == null)
                {
                    return;
                }
                HashSet<GameItem> seen = new HashSet<GameItem>();
                foreach (GameItem item in CollectLoadedItems(entry))
                {
                    RestoreBoxGeometry(item, seen);
                }
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("restore box geometry failed: " + e);
            }
        }

        // 读档根遍历：GetAllItems 覆盖商店各库存，parked 与 stashHolder/hireling/sold 需额外并入顶层子物品。
        private static List<GameItem> CollectLoadedItems(EmporiumEntry entry)
        {
            List<GameItem> all = new List<GameItem>();
            foreach (GameItem item in entry.GetAllItems())
            {
                if (item != null)
                {
                    all.Add(item);
                }
            }
            foreach (GameItem item in HiddenStashHelper.GetParkedItems())
            {
                if (item != null)
                {
                    all.Add(item);
                }
            }
            AppendRootItems(entry.stashHolderElement, all);
            AppendRootItems(entry.hirelingInv, all);
            AppendRootItems(entry.soldElement, all);
            return all;
        }

        private static void AppendRootItems(GameInventory root, List<GameItem> all)
        {
            if (root == null)
            {
                return;
            }
            foreach (GameItem child in root.childItems)
            {
                if (child != null)
                {
                    all.Add(child);
                }
            }
        }

        // 单箱还原：形状标签还原 + 空箱补排队。seen 去重保证同一箱子只处理一次。
        private static void RestoreBoxGeometry(GameItem item, HashSet<GameItem> seen)
        {
            if (item == null || !IsStartingBox(item) || !seen.Add(item))
            {
                return;
            }
            try
            {
                GameGridInventory grid = item.contentWindow != null ? item.contentWindow.child as GameGridInventory : null;
                if (grid == null)
                {
                    return;
                }
                // 读档重建后工厂已锁上插入，这里再确保一次，防止后续流程改回可插入。
                grid.overrideLockInsert = true;
                if (grid.inventoryShape != null && item.IsTag(WidthTag) && item.IsTag(HeightTag))
                {
                    int width = item.GetTagReadonly(WidthTag).GetInt();
                    int height = item.GetTagReadonly(HeightTag).GetInt();
                    if (width > 0 && height > 0
                        && (grid.inventoryShape.width != width || grid.inventoryShape.height != height))
                    {
                        // 与 EmporiumEntry.SetSmallInv 的改形流程一致（248953-248959）：改形状后依次校验网格与窗口。
                        grid.SetShape(width, height);
                        grid.Validate();
                        item.contentWindow.Validate();
                    }
                }
                // 标签缺失或形状本就一致时也要继续走到这里：空箱判定不依赖形状标签。
                // 只有已挂到父库存（parentInventory != null）才排队，避免打断仍在解码/构造中的箱子；
                // TickDeferredDestroy 会再核对一次未销毁、网格为空、仍挂在父库存上。
                if (grid.childItems.Count == 0 && item.parentInventory != null)
                {
                    if (!_deferredDestroy.Contains(item))
                    {
                        _deferredDestroy.Add(item);
                    }
                }
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("restore box geometry failed for " + item.identifier + ": " + e);
            }
        }

        // 读档兜底：遍历所有根库存里的初始箱子，把箱内每个顶层子物品整棵树重新冻结。
        // 正常读档时子物品经 UncheckedAccept 放回会触发 onSlotAddItemEndFunc 自动冻结，
        // 这里再扫一遍，覆盖回调未触发或工厂重建路径差异的情况（FreezeTree 幂等）。
        private static void FreezeLoadedBoxContents()
        {
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry == null)
            {
                return;
            }
            HashSet<GameItem> seen = new HashSet<GameItem>();
            foreach (GameItem item in CollectLoadedItems(entry))
            {
                FreezeBoxContents(item, seen);
            }
        }

        private static void FreezeBoxContents(GameItem item, HashSet<GameItem> seen)
        {
            if (item == null || !IsStartingBox(item) || !seen.Add(item))
            {
                return;
            }
            try
            {
                GameGridInventory grid = item.contentWindow != null ? item.contentWindow.child as GameGridInventory : null;
                if (grid == null)
                {
                    return;
                }
                foreach (GameItem child in grid.childItems)
                {
                    if (child != null)
                    {
                        // FreezeTree 递归冻结容器内部物品。
                        FreezeService.FreezeTree(child);
                    }
                }
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("freeze loaded box contents failed for " + item.identifier + ": " + e);
            }
        }

        // 商店日 1 卷帘门打开事件：模组常在开门时发放物品（送到主库存/柜台/展示柜），
        // 若仍处于新建存档会话且还没过日 1，则立即关闭主捕获窗口，并开一个 30 帧的补扫窗口，
        // 由 TickCapture 每帧抓取。
        // 订阅在 ModEntry，事件声明 Assembly-CSharp.decompiled.cs:261320，触发实现 261588-261590。
        internal static void OnShutterOpenedLate()
        {
            if (!StartingInventoryBoxMod.Active || !_newGameSession)
            {
                return;
            }
            StoreStation station = StoreStation.Instance;
            if (station == null || station.dayCounter > 1)
            {
                return;
            }
            _shutterOpened = true;
            _shutterSweepUntilFrame = Time.frameCount + ShutterSweepFrames;
            StartingBoxLog.Log("day 1 shutter opened: capture sweep until frame " + _shutterSweepUntilFrame);
        }

        // 新建存档捕获窗口：InitialSave 之后每帧由常驻 runner 调用。
        // 主窗口（卷帘门未开且初始窗口内）或日 1 卷帘门 30 帧补扫窗口内，每帧扫四个顶层库存
        // （主库存、前柜台、后柜台、展示柜），把新出现且不在 _captured 里的非箱子物品按 MACHINE
        // 分类塞进对应初始箱子；缺箱时按需把箱子放进主库存。
        // 玩家开始拖拽物品时立即关闭捕获窗口；放不进箱子的物品留在原库存，后续帧继续重试。
        internal static void TickCapture()
        {
            if (!StartingInventoryBoxMod.Active || !_newGameSession)
            {
                return;
            }
            if (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem)
            {
                // 玩家开始拖拽物品即视为已开始交互，立即关闭全部捕获窗口。
                CloseCaptureWindows();
                return;
            }
            int frame = Time.frameCount;
            if (_captureFirstFrame < 0)
            {
                _captureFirstFrame = frame;
            }
            bool mainWindow = !_shutterOpened && frame - _captureFirstFrame <= CaptureWindowFrames;
            bool shutterSweep = _shutterOpened && _shutterSweepUntilFrame >= 0 && frame <= _shutterSweepUntilFrame;
            if (!mainWindow && !shutterSweep)
            {
                return;
            }
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry == null)
            {
                // 场景切换/回主菜单时商店实例已销毁；不清会话状态，避免误伤随后的读档提示或新档窗口。
                return;
            }
            try
            {
                List<GameItem> itemList = new List<GameItem>();
                List<GameItem> machineList = new List<GameItem>();
                Dictionary<GameItem, string> sources = new Dictionary<GameItem, string>();
                CollectCandidates(entry, itemList, machineList, sources);
                if (itemList.Count == 0 && machineList.Count == 0)
                {
                    return;
                }

                GameGridInventory mainInv = entry.invElement;
                CaptureIntoCandidateBoxes(mainInv, itemList, machineList, sources);
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("capture tick failed: " + e);
            }
        }

        // 新建存档拦截入口：挂在 PlayerStore.InitialSave 的 Prefix 上。
        // 此时 HandleInitialItem、HandleSkipIntro、HandleNewGamePerk 都已把初始物品发完，
        // 且 InitialSave 只在新建存档分支被调用（Assembly-CSharp.decompiled.cs:247751-247758）。
        // 原版初始物品之外，部分模组会在 InitialSave Postfix 或稍后把物品发到主库存/柜台/展示柜，
        // 因此这里先扫一次四个顶层库存并开启帧捕获窗口，后续由 TickCapture 继续兜底。
        internal static void InterceptStartingItems()
        {
            if (!StartingInventoryBoxMod.Active)
            {
                return;
            }
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry == null || entry.invElement == null || PlayerStore.Instance == null)
            {
                return;
            }
            // 每次新档 InitialSave 都开启一个全新的帧捕获窗口；_captured 在会话内保留，
            // 每次拦截只处理尚未捕获的物品，避免重复搬运。
            _newGameSession = true;
            _captured.Clear();
            _shutterOpened = false;
            _captureFirstFrame = -1;
            _shutterSweepUntilFrame = -1;
            try
            {
                GameGridInventory mainInv = entry.invElement;
                List<GameItem> itemList = new List<GameItem>();
                List<GameItem> machineList = new List<GameItem>();
                int skipped = CollectCandidates(entry, itemList, machineList, null);

                // 先解析两类箱子，再复用已放置的箱子并预填新箱，最后尝试把它们放进主库存。
                CaptureIntoCandidateBoxes(mainInv, itemList, machineList, null);

                int movedItems = CountCaptured(itemList);
                int movedMachines = CountCaptured(machineList);
                int left = (itemList.Count - movedItems) + (machineList.Count - movedMachines);
                StartingBoxLog.Log(
                    "new game intercepted: items " + movedItems + "/" + itemList.Count +
                    ", machines " + movedMachines + "/" + machineList.Count +
                    ", left in starting inventories " + left +
                    ", skipped " + skipped);
            }
            catch (Exception e)
            {
                // Prefix 内部吞掉异常：绝不能挡住 InitialSave 本身。
                StartingBoxLog.Error("intercept failed: " + e);
            }
            try
            {
                StartingBoxNotice.ScheduleFreezeNotice();
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("schedule freeze notice failed: " + e);
            }
        }

        // 收集四个顶层库存里的候选物品并按 MACHINE 分类；跳过原版残骸、初始箱子本身与本次会话已捕获的物品。
        // 四个库存字段见 EmporiumEntry：invElement 247451、showcaseElement 247455、
        // frontInvinvElement 247473、backInvinvElement 247477。
        private static int CollectCandidates(EmporiumEntry entry, List<GameItem> itemList, List<GameItem> machineList, Dictionary<GameItem, string> sources)
        {
            int skipped = 0;
            HashSet<GameItem> seen = new HashSet<GameItem>();
            skipped += CollectFromInventory(entry.invElement, "main inventory", itemList, machineList, sources, seen);
            skipped += CollectFromInventory(entry.backInvinvElement, "back counter", itemList, machineList, sources, seen);
            skipped += CollectFromInventory(entry.frontInvinvElement, "front counter", itemList, machineList, sources, seen);
            skipped += CollectFromInventory(entry.showcaseElement, "showcase", itemList, machineList, sources, seen);
            return skipped;
        }

        private static int CollectFromInventory(GameInventory inventory, string label, List<GameItem> itemList, List<GameItem> machineList, Dictionary<GameItem, string> sources, HashSet<GameItem> seen)
        {
            int skipped = 0;
            if (inventory == null)
            {
                return skipped;
            }
            foreach (GameItem item in inventory.childItems)
            {
                if (IsExcludedFromBox(item))
                {
                    skipped++;
                    continue;
                }
                if (IsStartingBox(item) || _captured.Contains(item))
                {
                    continue;
                }
                if (!seen.Add(item))
                {
                    continue;
                }
                if (sources != null)
                {
                    sources[item] = label;
                }
                // 机器判定沿用游戏自己的物品类型："MACHINE"（如 MachineHelper 系列 SetGameItemType("MACHINE")）。
                if (item.IsGameItemType("MACHINE"))
                {
                    machineList.Add(item);
                }
                else
                {
                    itemList.Add(item);
                }
            }
            return skipped;
        }

        // 在四个顶层库存里找已存在的分类箱子（可能在主库存，也可能在柜台/展示柜）。
        private static bool FindBoxGrid(string id, out GameItem box)
        {
            box = null;
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry == null)
            {
                return false;
            }
            GameInventory[] roots = new GameInventory[]
            {
                entry.invElement,
                entry.backInvinvElement,
                entry.frontInvinvElement,
                entry.showcaseElement
            };
            foreach (GameInventory root in roots)
            {
                if (root == null)
                {
                    continue;
                }
                foreach (GameItem child in root.childItems)
                {
                    if (child != null && child.identifier == id)
                    {
                        box = child;
                        return true;
                    }
                }
            }
            return false;
        }

        private sealed class BoxRequest
        {
            internal string Id;
            internal string DisplayName;
            internal GameItem Box;
            internal GameGridInventory Grid;
            internal List<GameItem> Items;
            internal bool Created;
            internal List<GameItem> MovedItems = new List<GameItem>();
            internal Dictionary<GameItem, GridShape> OriginalShapes = new Dictionary<GameItem, GridShape>();
        }

        // 两类箱子先解析但暂不放置新箱：已有箱子直接复用；新箱保持未放置，等预填腾出主库存后再统一尝试放置。
        private static BoxRequest ResolveBoxRequest(GameGridInventory mainInv, string id, string displayName, List<GameItem> items)
        {
            if (items == null || items.Count == 0)
            {
                return null;
            }
            BoxRequest request = new BoxRequest();
            request.Id = id;
            request.DisplayName = displayName;
            request.Items = items;

            GameItem existing;
            if (FindBoxGrid(id, out existing))
            {
                if (existing == null)
                {
                    return null;
                }
                GameGridInventory existingGrid = existing.contentWindow != null ? existing.contentWindow.child as GameGridInventory : null;
                if (existingGrid == null)
                {
                    StartingBoxLog.Warn("existing box has no grid window: " + id);
                    return null;
                }
                request.Box = existing;
                request.Grid = existingGrid;
                return request;
            }
            if (mainInv == null)
            {
                StartingBoxLog.Warn("main inventory unavailable for " + id);
                return null;
            }

            GameItem created = DirectoryMaster.Item(id, true);
            if (created == null || !IsStartingBox(created))
            {
                StartingBoxLog.Warn("box factory not available: " + id);
                if (created != null)
                {
                    created.Destroy();
                }
                return null;
            }
            GameGridInventory createdGrid = created.contentWindow != null ? created.contentWindow.child as GameGridInventory : null;
            if (createdGrid == null)
            {
                StartingBoxLog.Warn("box has no grid window: " + id);
                created.Destroy();
                return null;
            }
            request.Box = created;
            request.Grid = createdGrid;
            request.Created = true;
            return request;
        }

        // 捕获总流程：先解析两类箱子并复用已放置的箱子，再预填未放置新箱、整批尝试放置，
        // 任一新箱放不下就整批回滚；全部放好后先登记主库存预填物品，再用原 FillIntoBox 收剩余物品。
        private static void CaptureIntoCandidateBoxes(GameGridInventory mainInv, List<GameItem> itemList, List<GameItem> machineList, Dictionary<GameItem, string> sources)
        {
            BoxRequest itemRequest = ResolveBoxRequest(mainInv, ItemBoxId, ItemBoxName, itemList);
            BoxRequest machineRequest = ResolveBoxRequest(mainInv, MachineBoxId, MachineBoxName, machineList);

            if (itemRequest != null && !itemRequest.Created)
            {
                FillAndCleanupBox(itemRequest, itemRequest.Items, sources);
            }
            if (machineRequest != null && !machineRequest.Created)
            {
                FillAndCleanupBox(machineRequest, machineRequest.Items, sources);
            }

            List<BoxRequest> pending = new List<BoxRequest>();
            if (itemRequest != null && itemRequest.Created)
            {
                pending.Add(itemRequest);
            }
            if (machineRequest != null && machineRequest.Created)
            {
                pending.Add(machineRequest);
            }
            if (pending.Count == 0)
            {
                return;
            }

            foreach (BoxRequest request in pending)
            {
                PrefillPendingBox(request, mainInv);
            }
            if (!TryPlacePendingBoxes(mainInv, pending))
            {
                RollbackPendingBoxes(mainInv, pending);
                return;
            }

            foreach (BoxRequest request in pending)
            {
                foreach (GameItem item in request.MovedItems)
                {
                    if (item == null)
                    {
                        continue;
                    }
                    try
                    {
                        FreezeService.FreezeTree(item);
                    }
                    catch (Exception e)
                    {
                        StartingBoxLog.Error("freeze moved item failed for " + item.identifier + ": " + e);
                    }
                    _captured.Add(item);
                }
            }
            foreach (BoxRequest request in pending)
            {
                // 预填失败的物品仍在主库存，留给下一帧重试；这里只收已经在其它起始库存里的剩余候选。
                List<GameItem> remaining = new List<GameItem>();
                foreach (GameItem item in request.Items)
                {
                    if (item != null && item.parentInventory != mainInv)
                    {
                        remaining.Add(item);
                    }
                }
                FillAndCleanupBox(request, remaining, sources);
            }
        }

        private static void FillAndCleanupBox(BoxRequest request, List<GameItem> items, Dictionary<GameItem, string> sources)
        {
            if (request == null || request.Box == null || request.Grid == null)
            {
                return;
            }
            FillIntoBox(request.Box, request.Grid, items);
            if (sources != null)
            {
                LogLateCaptures(items, request.Box, sources);
            }
            CleanupEmptyBox(request.Box, request.Grid);
        }

        // 新箱尚未放置时，先把该分类仍在主库存里的整叠物品搬进去腾出 2×2 空间。
        // 仅预填期间临时放行插入；必须整叠搬移，不能用会合并同类堆叠的 TryAcceptAll。
        private static void PrefillPendingBox(BoxRequest request, GameGridInventory mainInv)
        {
            if (request == null || !request.Created || request.Box == null || request.Grid == null || mainInv == null)
            {
                return;
            }
            request.Grid.EnableTag(FillingTag);
            request.Grid.overrideLockInsert = false;
            try
            {
                foreach (GameItem item in request.Items)
                {
                    if (IsExcludedFromBox(item) || _captured.Contains(item))
                    {
                        continue;
                    }
                    if (item.parentInventory != mainInv)
                    {
                        continue;
                    }
                    GridShape originalShape = new GridShapeBuilder(item.modifiedShape).Build();
                    if (TryMoveWholeItem(request.Grid, item, originalShape))
                    {
                        request.OriginalShapes[item] = originalShape;
                        request.MovedItems.Add(item);
                    }
                    else
                    {
                        StartingBoxLog.Warn("could not prefill '" + item.identifier + "' into " + request.Box.identifier);
                    }
                }
            }
            finally
            {
                request.Grid.DisableTag(FillingTag);
                request.Grid.overrideLockInsert = true;
            }
        }

        private static bool TryPlacePendingBoxes(GameGridInventory mainInv, List<BoxRequest> pending)
        {
            foreach (BoxRequest request in pending)
            {
                GraphUtils.TryAcceptAll(mainInv, request.Box);
                if (mainInv == null || request.Box == null || request.Box.parentInventory != mainInv)
                {
                    StartingBoxLog.Warn("main inventory has no room for " + request.Id + " (" + request.DisplayName + "); leaving its items in starting inventories");
                    return false;
                }
            }
            return true;
        }

        // 放置失败时回滚整笔事务：先移出已放进主库存的新箱，再逆序把预填物品搬回主库存。
        // 只有确认网格清空且箱子不挂在任何库存上时才销毁；仍有子物品的箱子绝不 Destroy。
        private static void RollbackPendingBoxes(GameGridInventory mainInv, List<BoxRequest> pending)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                BoxRequest request = pending[i];
                if (request == null || request.Box == null)
                {
                    continue;
                }
                if (mainInv != null && request.Box.parentInventory == mainInv)
                {
                    if (!mainInv.Expel(request.Box) || request.Box.parentInventory != null)
                    {
                        StartingBoxLog.Error("rollback could not remove " + request.Id + " from main inventory");
                    }
                }
            }

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                BoxRequest request = pending[i];
                if (request == null || request.Box == null || request.Grid == null)
                {
                    continue;
                }
                bool rollbackOk = true;
                for (int j = request.MovedItems.Count - 1; j >= 0; j--)
                {
                    GameItem item = request.MovedItems[j];
                    if (item == null)
                    {
                        continue;
                    }
                    GridShape originalShape;
                    if (!request.OriginalShapes.TryGetValue(item, out originalShape) || originalShape == null)
                    {
                        StartingBoxLog.Error("rollback missing original shape for " + request.Id + ": " + item.identifier);
                        originalShape = new GridShapeBuilder(item.modifiedShape).Build();
                    }
                    if (mainInv == null
                        || !TryMoveWholeItem(mainInv, item, originalShape)
                        || item.parentInventory != mainInv)
                    {
                        rollbackOk = false;
                        StartingBoxLog.Error("rollback item failed for " + request.Id + ": " + item.identifier);
                    }
                }
                if (!rollbackOk || request.Grid.childItems.Count > 0)
                {
                    StartingBoxLog.Error("rollback left contents in " + request.Id + "; keeping the box");
                    continue;
                }
                if (request.Box.parentInventory != null)
                {
                    StartingBoxLog.Error("rollback box still has a parent inventory: " + request.Id);
                    continue;
                }
                try
                {
                    request.Box.Destroy();
                }
                catch (Exception e)
                {
                    StartingBoxLog.Error("rollback destroy failed for " + request.Id + ": " + e);
                }
            }
        }

        // 整件移动（不拆分、不合并堆叠）到目标网格；失败时避免留下无父库存的孤儿物品。
        // TryInventorySlot: Assembly-CSharp.decompiled.cs:221636；TryAcceptOnce: 230185-230224；
        // Expel: 221755-221788；形状构造/变换: 220269。
        private static bool TryMoveWholeItem(GameGridInventory destination, GameItem item, GridShape preferredShape)
        {
            if (destination == null || item == null || item.unitCount <= 0 || item.parentInventory == null)
            {
                return false;
            }
            GameInventory source = item.parentInventory;
            if (source == destination)
            {
                return false;
            }
            int unitCount = item.unitCount;
            SlotMarker slot = destination.TryInventorySlot(
                item,
                unitCount,
                new Vector2(float.NaN, float.NaN),
                preferredShape,
                item.modifiedState);
            if (!IsWholeItemSlot(slot, item, unitCount))
            {
                slot = FindWholeItemSlot(destination, item, unitCount, preferredShape);
            }
            if (slot == null)
            {
                return false;
            }
            int moved = slot.TryAcceptOnce(unitCount);
            if (moved != unitCount || item.parentInventory != destination || item.unitCount <= 0)
            {
                if (item.parentInventory == null)
                {
                    item.modifiedShape = preferredShape;
                    if (!source.UncheckedAccept(item))
                    {
                        StartingBoxLog.Error("restore item after failed move failed: " + item.identifier);
                    }
                }
                return false;
            }
            return true;
        }

        // 兜底搜索顺序与 vanilla TryFindOneValidInventorySlot 一致：2 种翻转 × 4 种朝向 × y × x
        // （Assembly-CSharp.decompiled.cs:221897-221914），但只接受不合并堆叠的槽位。
        private static SlotMarker FindWholeItemSlot(GameGridInventory destination, GameItem item, int unitCount, GridShape originalShape)
        {
            if (destination.inventoryShape == null)
            {
                return null;
            }
            GridShapeBuilder builder = new GridShapeBuilder(originalShape);
            for (int flipIndex = 0; flipIndex < 2; flipIndex++)
            {
                for (int orientationIndex = 0; orientationIndex < 4; orientationIndex++)
                {
                    for (int y = 0; y < destination.inventoryShape.height; y++)
                    {
                        for (int x = 0; x < destination.inventoryShape.width; x++)
                        {
                            bool flipped = flipIndex != 0;
                            int orientation = 4 - orientationIndex;
                            builder.SetTransform(x, y, flipped, orientation);
                            SlotMarker slot = destination.TryInventorySlot(
                                item,
                                unitCount,
                                new Vector2(float.NaN, float.NaN),
                                builder,
                                item.modifiedState);
                            if (IsWholeItemSlot(slot, item, unitCount))
                            {
                                return slot;
                            }
                        }
                    }
                }
            }
            return null;
        }

        private static bool IsWholeItemSlot(SlotMarker slot, GameItem item, int unitCount)
        {
            return slot != null
                && slot.item == item
                && slot.targetItem == null
                && slot.numTransfer >= unitCount;
        }

        // 在 FillingTag 临时放行期间把物品移进箱子网格；放箱失败时保留在原库存。
        // 每个成功入箱的物品都冻结整棵物品树并记入 _captured，后续扫描不会再次搬运。
        private static void FillIntoBox(GameItem box, GameGridInventory grid, List<GameItem> items)
        {
            if (box == null || grid == null || items == null || items.Count == 0)
            {
                return;
            }
            grid.EnableTag(FillingTag);
            grid.overrideLockInsert = false;
            try
            {
                foreach (GameItem item in items)
                {
                    if (IsExcludedFromBox(item) || _captured.Contains(item))
                    {
                        continue;
                    }
                    // TryAcceptAll 会把物品从原库存（主库存或柜台/展示柜）Expel 出来再 UncheckedAccept 进箱子
                    // （SlotMarker.TryAcceptOnce: Assembly-CSharp.decompiled.cs:230185-230224）。
                    GraphUtils.TryAcceptAll(grid, item);
                    if (item.parentInventory != grid)
                    {
                        StartingBoxLog.Warn("could not move '" + item.identifier + "' into " + box.identifier);
                        continue;
                    }
                    try
                    {
                        FreezeService.FreezeTree(item);
                    }
                    catch (Exception e)
                    {
                        StartingBoxLog.Error("freeze moved item failed for " + item.identifier + ": " + e);
                    }
                    _captured.Add(item);
                }
            }
            finally
            {
                // 无论填充是否抛异常都要关掉临时放行并恢复插入锁。
                grid.DisableTag(FillingTag);
                grid.overrideLockInsert = true;
            }
        }

        // 补扫窗口内每个成功入箱的物品打一行日志，带上它被捕获前所在的库存。
        private static void LogLateCaptures(List<GameItem> items, GameItem box, Dictionary<GameItem, string> sources)
        {
            if (items == null || box == null)
            {
                return;
            }
            foreach (GameItem item in items)
            {
                if (item == null || !_captured.Contains(item))
                {
                    continue;
                }
                string source = "inventory";
                if (sources != null)
                {
                    string found;
                    if (sources.TryGetValue(item, out found) && !string.IsNullOrEmpty(found))
                    {
                        source = found;
                    }
                }
                StartingBoxLog.Log("late capture: '" + item.identifier + "' -> " + box.identifier + " from " + source);
            }
        }

        // 一个物品都没装进去时把空箱排队销毁；下一帧 TickDeferredDestroy 会复核网格为空再动手。
        private static void CleanupEmptyBox(GameItem box, GameGridInventory grid)
        {
            if (box == null || grid == null || grid.childItems.Count > 0)
            {
                return;
            }
            if (!_deferredDestroy.Contains(box))
            {
                _deferredDestroy.Add(box);
            }
        }

        private static int CountCaptured(List<GameItem> items)
        {
            int count = 0;
            foreach (GameItem item in items)
            {
                if (item != null && _captured.Contains(item))
                {
                    count++;
                }
            }
            return count;
        }
    }
}
