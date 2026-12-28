using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace StartingInventoryBox
{
    // 冻结物品（及其后代）与原版杂项入口的隔离补丁。补丁类由 ModLoader 对本程序集 PatchAll 自动挂载
    // （ModEntry.cs:8-9；Assembly-CSharp.decompiled.cs:263691）。
    // 冻结判定统一走 FreezeService.IsFrozen（物品自身或任一祖先带 STARTING_BOX_FROZEN_TAG）。

    // 1. 典当/回收资格：冻结物品不得被判定为可回收。
    // 原版 IsEligibleForRepo 供 GetRandomBurglaryEligibleItem / GetAllRepoEligibleItems / IsEnoughForRepo
    // 等路径过滤（Assembly-CSharp.decompiled.cs:123265-123347，调用点另见 229550）。
    [HarmonyPatch(typeof(PlayerStore), "IsEligibleForRepo")]
    internal static class PlayerStoreIsEligibleForRepoPatch
    {
        private static bool Prefix(GameItem gameItem, ref bool __result)
        {
            if (FreezeService.IsFrozen(gameItem))
            {
                // 冻结物品仍在箱内，不参与回收/盗窃资格评估；返回 false 跳过原版后续判断。
                __result = false;
                return false;
            }
            return true;
        }
    }

    // 2. 盗窃/保险销毁：冻结物品直接跳过，防止游戏把它从箱内销毁
    // （Assembly-CSharp.decompiled.cs:123236-123245，原版末尾调用 gameItem.Destroy()）。
    [HarmonyPatch(typeof(PlayerStore), "StealItem")]
    internal static class PlayerStoreStealItemPatch
    {
        private static bool Prefix(GameItem gameItem)
        {
            if (FreezeService.IsFrozen(gameItem))
            {
                // 与 IsEligibleForRepo 互为兜底：即使调用方没先过滤，也不会销毁冻结物品。
                return false;
            }
            return true;
        }
    }

    // 3. 随机物品：原版只排除 IMPORTANT_TAG（Assembly-CSharp.decompiled.cs:123252-123263），这里补上冻结过滤。
    // 反编译全量检索未见 GetRandomItem 调用点，属前瞻性防御；逻辑与原版保持一致，只多冻结过滤。
    [HarmonyPatch(typeof(PlayerStore), "GetRandomItem")]
    internal static class PlayerStoreGetRandomItemPatch
    {
        private static bool Prefix(ref GameItem __result)
        {
            List<GameItem> candidates = new List<GameItem>();
            foreach (GameItem item in EmporiumEntry.Instance.GetAllOwnedItems())
            {
                // 原版 IMPORTANT_TAG 条件（123254-123256）与冻结过滤同时满足才入候选。
                if (!item.IsTag("IMPORTANT_TAG") && !FreezeService.IsFrozen(item))
                {
                    candidates.Add(item);
                }
            }
            if (candidates.Count < 1)
            {
                // 与原版一致：无候选返回 null（123257-123260）。
                __result = null;
                return false;
            }
            // 原版用闭区间随机下标（123261），此处照抄。
            int randomInt = RNG.GetRandomInt(0, candidates.Count - 1);
            __result = candidates[randomInt];
            return false;
        }
    }

    // 4. 夜间清空前台：原版会销毁前台全部顶层物品（Assembly-CSharp.decompiled.cs:248420-248430，
    // 调用点 3417 / 122762 / 248259）。若初始箱子被挪到前台，原版会把箱子连同冻结内容一起销毁；
    // 这里只保留初始箱子本身，其余行为（nuclear_waste 计数、Destroy）按原版逐行照抄。
    // 冻结但不是初始箱子的物品不再跳过，维持原版清台语义。
    [HarmonyPatch(typeof(EmporiumEntry), "ClearFrontInv")]
    internal static class EmporiumEntryClearFrontInvPatch
    {
        private static bool Prefix(EmporiumEntry __instance)
        {
            if (__instance == null || __instance.frontInvinvElement == null)
            {
                // 实例或前台库存不可用时交回原版，避免空引用打断夜间流程。
                return true;
            }
            try
            {
                foreach (GameItem item in __instance.frontInvinvElement.childItems.ToList())
                {
                    if (item == null)
                    {
                        continue;
                    }
                    if (item.identifier.Equals("nuclear_waste"))
                    {
                        // 原版在销毁前统计留在柜台的核废料（248424-248427）。
                        PlayerStore.GetStoreClientData().nuclearWasteLeftOnCounter++;
                    }
                    if (StartingBoxes.IsStartingBox(item))
                    {
                        // 只保留初始箱子本身：箱子连同内部冻结内容不随夜间清台销毁；
                        // 其他冻结物品仍按原版语义销毁。
                        continue;
                    }
                    item.Destroy();
                }
            }
            catch (Exception e)
            {
                // 已部分销毁时无法回滚，返回 false 避免原版对同一批物品重复 Destroy，只记日志。
                StartingBoxLog.Error("EmporiumEntry.ClearFrontInv prefix failed: " + e);
                return false;
            }
            return false;
        }
    }

    // 未挂 CurrentConverterHelper.UpdateServiceCost：原版（Assembly-CSharp.decompiled.cs:43940-43984）
    // 在结尾写私有静态字段 nightEnergyFromReactor（43666 声明为 private static int，43982 赋值），
    // 公开途径无法写入；按约定不引入反射，跳过此补丁并上报。
}
