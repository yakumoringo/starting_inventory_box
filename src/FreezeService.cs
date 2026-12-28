using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace StartingInventoryBox
{
    // 初始箱子内物品的「冻结」核心：冻结期间物品自身及全部后代不参与原版周期运算，
    // 取出后解除冻结并恢复原回调。依据反编译 decomp_vanilla/asm/Assembly-CSharp.decompiled.cs（DCS）：
    // - GameItem 的 5 个周期回调：onCycleEndEarlySlotItemFunc / onCycleEndSlotItemFunc /
    //   onCycleEndLateSlotItemFunc / onTurnEndSlotItemFunc / onOneSecondItemFunc（225819-225827）；
    //   onOneSecondItemFunc 每秒由 EmporiumEntry.Update（247951-247964）调用，并在夜间化学模拟
    //   ChemicalHelper.RunNightlyChemicalSimulation 里循环 360 次调用（41499-41536）；
    //   4 个周期回调由 PlayerStore.EndNight（122715、122767、122773）等路径调用。
    // - 标签走 TagSystem：IsTag 读 modifiedState（226370-226373）；EnableTag / DisableTag 改 state
    //   并默认触发 ValidateShapeState（226459-226485）；ValidateShapeState 重新同步 modifiedState
    //   并刷新渲染（227121-227142）。因此冻结标签放 state，由校验同步到 modifiedState。
    // - 后代收集用 GraphUtils.FindAllChildrenType<GameItem>（219780-219814，只含后代不含根，
    //   沿 children 遍历，见 225703-225722），能覆盖机器/容器内嵌套的物品。
    // - 父物品链：GameItem.parentInventory（225720）→ GameInventory.GetParentItem（222988-222996）。
    internal static class FreezeService
    {
        internal const string FrozenTag = "STARTING_BOX_FROZEN_TAG";

        // 回调包装器每次触发都要沿父链判断冻结状态；最多上溯 32 层，避免异常父链成环时死循环。
        private const int MaxAncestorDepth = 32;

        // 原版 5 个周期回调的原始委托快照。物品首次被冻结时保存，解冻时原样还原。
        // 用 ConditionalWeakTable 以物品为弱键：即使物品被原版销毁，也不会被本表拖住无法回收。
        private static readonly ConditionalWeakTable<GameItem, SavedCallbacks> _originals =
            new ConditionalWeakTable<GameItem, SavedCallbacks>();

        // 物品自身或任一祖先带冻结标签即视为冻结。回调包装器依赖它，
        // 这样即使子物品没有独立包装（或刚被塞进已冻结的机器），也能按祖先标签跳过周期运算。
        internal static bool IsFrozen(GameItem item)
        {
            GameItem current = item;
            for (int depth = 0; depth < MaxAncestorDepth && current != null; depth++)
            {
                if (current.IsTag(FrozenTag))
                {
                    return true;
                }
                GameInventory parentInventory = current.parentInventory;
                current = parentInventory != null ? parentInventory.GetParentItem() : null;
            }
            return false;
        }

        // 冻结整棵物品树：根物品本身 + 全部后代（含机器/容器内部嵌套物品）。
        internal static void FreezeTree(GameItem item)
        {
            if (item == null)
            {
                return;
            }
            List<GameItem> tree = CollectTree(item, "FreezeTree");
            foreach (GameItem current in tree)
            {
                try
                {
                    FreezeOne(current);
                }
                catch (Exception e)
                {
                    // 单个物品失败不影响同树其它物品；下次扫描到该箱子时会再次尝试冻结。
                    StartingBoxLog.Warn("FreezeTree item failed (" + current.identifier + "): " + e);
                }
            }
        }

        // 解冻整棵物品树：恢复原始回调、摘除冻结标签并重新校验以刷新遮罩。
        internal static void UnfreezeTree(GameItem item)
        {
            if (item == null)
            {
                return;
            }
            List<GameItem> tree = CollectTree(item, "UnfreezeTree");
            foreach (GameItem current in tree)
            {
                try
                {
                    UnfreezeOne(current);
                }
                catch (Exception e)
                {
                    StartingBoxLog.Warn("UnfreezeTree item failed (" + current.identifier + "): " + e);
                }
            }
        }

        // 清理跟踪状态。这里有意不做任何清空：原始委托快照必须跨停用/启用与存档切换存活，
        // 若替换 ConditionalWeakTable 会丢掉已接管物品的原始回调，包装器无法还原，
        // 下次冻结还会在旧包装器外再包一层（包装叠加）。表以物品为弱键，不会拖住已销毁物品的回收。
        internal static void Reset()
        {
            // 安全空操作：原始快照在解冻（UnfreezeOne）时逐物品 Remove。
        }

        // 收集根与全部后代。FindAllChildrenType 只返回后代、不含根（219780-219814），这里补上根；
        // 遍历失败时退化为只处理根并记 Error，避免整棵树完全不冻结。
        private static List<GameItem> CollectTree(GameItem item, string reason)
        {
            List<GameItem> tree = new List<GameItem>();
            if (item == null)
            {
                return tree;
            }
            tree.Add(item);
            try
            {
                List<GameItem> descendants = GraphUtils.FindAllChildrenType<GameItem>(item);
                foreach (GameItem descendant in descendants)
                {
                    if (descendant != null && !tree.Contains(descendant))
                    {
                        tree.Add(descendant);
                    }
                }
            }
            catch (Exception e)
            {
                StartingBoxLog.Error(reason + " collect children failed: " + e);
            }
            return tree;
        }

        // 冻结单个物品：确保标签生效 → 安装回调包装器 → 必要时补一次校验。
        private static void FreezeOne(GameItem item)
        {
            if (item == null)
            {
                return;
            }
            bool alreadyTracked = _originals.TryGetValue(item, out SavedCallbacks saved);
            if (!alreadyTracked)
            {
                // 只在首次接管时捕获当前回调，之后重复冻结都从这份原始快照重新包装，
                // 不会把包装器再包一层。
                saved = CaptureCallbacks(item);
                _originals.Add(item, saved);
            }

            bool tagPresent = item.IsTag(FrozenTag);
            if (!tagPresent)
            {
                // EnableTag 改 state，默认 skipValidate=false 会触发 ValidateShapeState（226459-226471），
                // 把标签同步进 modifiedState 并刷新渲染（227121-227142）。
                // 若 state 里已有标签（仅 modifiedState 未同步），EnableTag 返回 false 且不校验，
                // 此时补一次校验，保证 IsFrozen 立刻读到标签。
                if (!item.EnableTag(FrozenTag))
                {
                    item.ValidateShapeState();
                }
            }

            bool wrappersChanged = InstallWrappers(item, saved);

            if (tagPresent && wrappersChanged)
            {
                // 标签已存在（读档恢复或先前已冻结）而本次才装上包装器：补一次校验，
                // 让依赖 Validate 的冻结表现（天蓝色遮罩等）立即刷新。
                item.ValidateShapeState();
            }
        }

        // 解冻单个物品：先还原原始回调并移除跟踪，再摘标签并统一重新校验一次。
        private static void UnfreezeOne(GameItem item)
        {
            if (item == null)
            {
                return;
            }
            SavedCallbacks saved;
            if (_originals.TryGetValue(item, out saved))
            {
                RestoreCallbacks(item, saved);
                // 移除条目后，下次冻结会重新捕获当时的回调，避免用旧快照覆盖之后新增/改写的回调。
                _originals.Remove(item);
            }

            // DisableTag 检查并修改 state（226473-226485）；跳过它内部的校验，
            // 由下面统一调用一次 ValidateShapeState，避免重复校验也确保包装器切回后状态刷新。
            bool removed = item.DisableTag(FrozenTag, skipValidate: true);
            if (!removed && !item.IsTag(FrozenTag))
            {
                // 本来就没有冻结标签（也未恢复过回调）：无需再校验。
                return;
            }
            // 重算 modifiedState 清掉冻结标签，并让天蓝色遮罩等表现按新状态刷新（227121-227142）。
            item.ValidateShapeState();
        }

        private static SavedCallbacks CaptureCallbacks(GameItem item)
        {
            SavedCallbacks saved = new SavedCallbacks();
            saved.CycleEndEarly = item.onCycleEndEarlySlotItemFunc;
            saved.CycleEnd = item.onCycleEndSlotItemFunc;
            saved.CycleEndLate = item.onCycleEndLateSlotItemFunc;
            saved.TurnEnd = item.onTurnEndSlotItemFunc;
            saved.OneSecond = item.onOneSecondItemFunc;
            return saved;
        }

        // 安装 5 个包装器；原始回调为 null 的属性保持 null，避免为不存在的行为挂无用委托。
        // 用 SavedCallbacks.Installed* 记录本服务装的包装器，重复调用 FreezeTree 时直接跳过。
        // containerTempTick 身份说明：原版 ChemicalHelper.InitContainerTempFunction 把容器的
        // onOneSecondItemFunc 设为静态委托 containerTempTick（DCS 40074-40077），夜间化学模拟用引用相等
        // 区分空液体容器（item.onOneSecondItemFunc != containerTempTick / == containerTempTick，DCS 41507-41511）。
        // 本服务只包装冻结（在初始箱内）的物品：未冻结的液体容器保留原版 containerTempTick 原始委托本身，
        // 原版身份判断与空容器优化不受影响；冻结容器被包装后，包装器在每秒路径与夜间模拟路径都会因
        // IsFrozen 提前返回（跳过）；解冻时 RestoreCallbacks 还原为原始委托。
        private static bool InstallWrappers(GameItem item, SavedCallbacks saved)
        {
            bool changed = false;
            if (item.onCycleEndEarlySlotItemFunc != saved.InstalledCycleEndEarly)
            {
                saved.InstalledCycleEndEarly = WrapCallback(saved.CycleEndEarly);
                item.onCycleEndEarlySlotItemFunc = saved.InstalledCycleEndEarly;
                changed = true;
            }
            if (item.onCycleEndSlotItemFunc != saved.InstalledCycleEnd)
            {
                saved.InstalledCycleEnd = WrapCallback(saved.CycleEnd);
                item.onCycleEndSlotItemFunc = saved.InstalledCycleEnd;
                changed = true;
            }
            if (item.onCycleEndLateSlotItemFunc != saved.InstalledCycleEndLate)
            {
                saved.InstalledCycleEndLate = WrapCallback(saved.CycleEndLate);
                item.onCycleEndLateSlotItemFunc = saved.InstalledCycleEndLate;
                changed = true;
            }
            if (item.onTurnEndSlotItemFunc != saved.InstalledTurnEnd)
            {
                saved.InstalledTurnEnd = WrapCallback(saved.TurnEnd);
                item.onTurnEndSlotItemFunc = saved.InstalledTurnEnd;
                changed = true;
            }
            if (item.onOneSecondItemFunc != saved.InstalledOneSecond)
            {
                saved.InstalledOneSecond = WrapCallback(saved.OneSecond);
                item.onOneSecondItemFunc = saved.InstalledOneSecond;
                changed = true;
            }
            return changed;
        }

        private static void RestoreCallbacks(GameItem item, SavedCallbacks saved)
        {
            item.onCycleEndEarlySlotItemFunc = saved.CycleEndEarly;
            item.onCycleEndSlotItemFunc = saved.CycleEnd;
            item.onCycleEndLateSlotItemFunc = saved.CycleEndLate;
            item.onTurnEndSlotItemFunc = saved.TurnEnd;
            item.onOneSecondItemFunc = saved.OneSecond;
            saved.InstalledCycleEndEarly = null;
            saved.InstalledCycleEnd = null;
            saved.InstalledCycleEndLate = null;
            saved.InstalledTurnEnd = null;
            saved.InstalledOneSecond = null;
        }

        // 包装器只在“未冻结”时转发给原始回调；冻结期间直接返回，跳过周期运算。
        // 原始回调自身的异常仍按原版行为向外传播，不额外改变游戏错误语义。
        private static Action<GameItem, GameInventory, SlotMarker> WrapCallback(
            Action<GameItem, GameInventory, SlotMarker> original)
        {
            if (original == null)
            {
                return null;
            }
            return (GameItem s, GameInventory inv, SlotMarker slot) =>
            {
                if (IsFrozen(s))
                {
                    return;
                }
                original(s, inv, slot);
            };
        }

        // 一次冻结期间保存的原始回调与当前已安装的包装器。
        private sealed class SavedCallbacks
        {
            internal Action<GameItem, GameInventory, SlotMarker> CycleEndEarly;
            internal Action<GameItem, GameInventory, SlotMarker> CycleEnd;
            internal Action<GameItem, GameInventory, SlotMarker> CycleEndLate;
            internal Action<GameItem, GameInventory, SlotMarker> TurnEnd;
            internal Action<GameItem, GameInventory, SlotMarker> OneSecond;
            internal Action<GameItem, GameInventory, SlotMarker> InstalledCycleEndEarly;
            internal Action<GameItem, GameInventory, SlotMarker> InstalledCycleEnd;
            internal Action<GameItem, GameInventory, SlotMarker> InstalledCycleEndLate;
            internal Action<GameItem, GameInventory, SlotMarker> InstalledTurnEnd;
            internal Action<GameItem, GameInventory, SlotMarker> InstalledOneSecond;
        }
    }
}
