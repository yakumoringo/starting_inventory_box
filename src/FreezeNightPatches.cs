using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace StartingInventoryBox
{
    // 直接夜间遍历/结算补丁：这些方法不经过 GameItem 的 5 个周期回调，
    // FreezeService 的回调包装器拦不住它们，因此按目标方法逐个加 Prefix。
    // 冻结判据统一用 FreezeService.IsFrozen(item)（自身或任一祖先带 STARTING_BOX_FROZEN_TAG）。

    // 赃物热度夜间衰减：StolenHelper.UpdateStolenItem(GameItem item)
    // 依据 Assembly-CSharp.decompiled.cs（DCS）84694-84734，每晚把 STOLEN_VALUE_INT 扣掉
    // 18（按违禁等级再减 2/4/6/8），扣到 0 以下就摘 STOLEN_TAG 并清零。
    // 冻结物品跳过整段，热度与标签原样保留。
    [HarmonyPatch(typeof(StolenHelper), "UpdateStolenItem")]
    internal static class StolenHelperUpdateStolenItemPatch
    {
        private static bool Prefix(GameItem item)
        {
            return !FreezeService.IsFrozen(item);
        }
    }

    // 使用次数夜间恢复：UseCountHelper.OnNight()，DCS 86273-86308。
    // 原版遍历 EmporiumEntry 全部物品 + 隐藏仓库停放物品，对 USE_COUNT 物品累计补充天数。
    // 这里整段重写并只跳过冻结物品：其余物品的进度与恢复节奏与原版逐行一致。
    [HarmonyPatch(typeof(UseCountHelper), "OnNight")]
    internal static class UseCountHelperOnNightPatch
    {
        private static bool Prefix()
        {
            List<GameItem> items;
            try
            {
                // 候选集与原版一致：店内全部物品 + 隐藏仓库停放物品（DCS 86275-86276）。
                // 准备阶段失败（如 EmporiumEntry.Instance 为 null）时交回原版 OnNight，
                // 不能因本补丁静默跳过全部使用次数恢复。
                EmporiumEntry entry = EmporiumEntry.Instance;
                if (entry == null)
                {
                    StartingBoxLog.Warn("UseCountHelper.OnNight prefix: EmporiumEntry.Instance is null, fallback to vanilla");
                    return true;
                }
                items = entry.GetAllItems();
                items.AddRange(HiddenStashHelper.GetParkedItems());
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("UseCountHelper.OnNight prefix setup failed, fallback to vanilla: " + e);
                return true;
            }
            foreach (GameItem item in items)
            {
                try
                {
                    // 非使用次数物品不参与，与原版判断一致（DCS 86279-86282）。
                    if (item == null || !item.IsTag("USE_COUNT_ITEM_TAG") || !item.IsTag("USE_COUNT_REFILL_DAYS_INT"))
                    {
                        continue;
                    }
                    // 冻结物品的补充进度与次数一律不动。
                    if (FreezeService.IsFrozen(item))
                    {
                        continue;
                    }
                    // 已满次数：进度清零并跳过（DCS 86283-86291）。
                    int max = item.GetTagReadonly("MAX_USE_COUNT_INT").GetInt();
                    if (item.GetTagReadonly("CURRENT_USE_COUNT_INT").GetInt() >= max)
                    {
                        item.ModifyTag("USE_COUNT_REFILL_PROGRESS_INT", (TagState state) =>
                        {
                            state.Enable().SetInt(0);
                        });
                        continue;
                    }
                    // 未满次数：进度 +1，达到补充天数则恢复 1 次并清零进度（DCS 86292-86302）。
                    int days = Mathf.Max(1, item.GetTagReadonly("USE_COUNT_REFILL_DAYS_INT").GetInt());
                    int progress = item.GetTagReadonly("USE_COUNT_REFILL_PROGRESS_INT").GetInt() + 1;
                    if (progress >= days)
                    {
                        UseCountHelper.ReplenishUseCount(item, 1);
                        progress = 0;
                    }
                    item.ModifyTag("USE_COUNT_REFILL_PROGRESS_INT", (TagState state) =>
                    {
                        state.Enable().SetInt(progress);
                    });
                }
                catch (Exception e)
                {
                    // 单个物品出错只记日志并继续，不中断其他物品的补充。
                    StartingBoxLog.Error("UseCountHelper.OnNight prefix item failed: " + e);
                }
            }
            // 准备与循环均已完成：跳过原版方法，避免冻结物品被原版再跑一遍。
            return false;
        }
    }

    // 冰箱夜间冷温物品清单：MachineFridge.ColdPassItems()（private static），DCS 100658-100663。
    // 返回玩家全部物品 + 隐藏仓库停放物品；ClearColdMarkers / HandleColdFeatureExpiry 等
    // 夜间流程都从这里取清单（DCS 100667、100677），过滤掉冻结物品即可整段跳过它们。
    [HarmonyPatch(typeof(MachineFridge), "ColdPassItems")]
    internal static class MachineFridgeColdPassItemsPatch
    {
        private static bool Prefix(ref List<GameItem> __result)
        {
            List<GameItem> list = PlayerStore.Instance.FindAllItem();
            list.AddRange(HiddenStashHelper.GetParkedItems());
            // 空引用与冻结物品一并剔除，后续调用方只拿到可参与冷温结算的物品。
            list.RemoveAll((GameItem item) => item == null || FreezeService.IsFrozen(item));
            __result = list;
            return false;
        }
    }

    // 冰箱冷藏标记：MachineFridge.ChillItem(GameItem item)，DCS 100570-100584。
    // 会摘 ICE_COLD_KEPT_TAG、改挂 CHILLED_KEPT_COLD_TAG 并加 chilled 特性；冻结物品跳过。
    [HarmonyPatch(typeof(MachineFridge), "ChillItem")]
    internal static class MachineFridgeChillItemPatch
    {
        private static bool Prefix(GameItem item)
        {
            return !FreezeService.IsFrozen(item);
        }
    }

    // 冰箱冷冻标记：MachineFridge.FreezeItem(GameItem item)，DCS 100606-100618。
    // 会挂 FROZEN_KEPT_FROZEN_TAG 并加 frozen 特性；冻结物品跳过。
    [HarmonyPatch(typeof(MachineFridge), "FreezeItem")]
    internal static class MachineFridgeFreezeItemPatch
    {
        private static bool Prefix(GameItem item)
        {
            return !FreezeService.IsFrozen(item);
        }
    }

    // 冰箱冰冷标记：MachineFridge.IceColdItem(GameItem item)，DCS 100635-100641。
    // 会摘 CHILLED_KEPT_COLD_TAG、改挂 ICE_COLD_KEPT_TAG 并换 iceCold 特性；冻结物品跳过。
    [HarmonyPatch(typeof(MachineFridge), "IceColdItem")]
    internal static class MachineFridgeIceColdItemPatch
    {
        private static bool Prefix(GameItem item)
        {
            return !FreezeService.IsFrozen(item);
        }
    }

    // 夜宵热量计算：StartingPerkContent.GetNightEatingKcal(GameItem item)，DCS 111653-111676。
    // 原版对重要物品/动物物品/锁后物品返回 0，否则按 CALORIE_VALUE_TAG 取热量（zerochew 固定 600）。
    // 冻结物品直接按 0 返回，避免被夜宵技能计入热量。
    [HarmonyPatch(typeof(StartingPerkContent), "GetNightEatingKcal")]
    internal static class StartingPerkContentGetNightEatingKcalPatch
    {
        private static bool Prefix(GameItem item, ref int __result)
        {
            if (!FreezeService.IsFrozen(item))
            {
                return true;
            }
            __result = 0;
            return false;
        }
    }

    // 液体容器环境降温：ChemicalHelper.HandleAmbientTempDrop(GameItem container)，DCS 39963-39983。
    // 每晚把容器温度向 26 度冷却；冻结容器跳过，温度保持不变。
    [HarmonyPatch(typeof(ChemicalHelper), "HandleAmbientTempDrop")]
    internal static class ChemicalHelperHandleAmbientTempDropPatch
    {
        private static bool Prefix(GameItem container)
        {
            return !FreezeService.IsFrozen(container);
        }
    }

    // 液体容器温度反应：ChemicalHelper.HandleTemperatureReaction(GameItem container)，DCS 40125-40138。
    // 触发微生物/催化/沸腾等一长串化学反应并刷新液体；冻结容器跳过整段反应链。
    [HarmonyPatch(typeof(ChemicalHelper), "HandleTemperatureReaction")]
    internal static class ChemicalHelperHandleTemperatureReactionPatch
    {
        private static bool Prefix(GameItem container)
        {
            return !FreezeService.IsFrozen(container);
        }
    }
}
