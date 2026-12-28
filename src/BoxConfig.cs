using System;
using UnityEngine;

namespace StartingInventoryBox
{
    // 可调项：箱子内部容量倍率，默认 2 = 玩家主库存栏（24×10）面积的两倍。
    // 箱子内部尺寸不随存档里的玩家库存形状变化，保证读档时 DirectoryMaster 重建的箱子网格与存档时一致。
    internal static class StartingBoxConfig
    {
        internal const int DefaultMultiplier = 2;
        private const int MinMultiplier = 1;
        private const int MaxMultiplier = 4;

        private static ConfigEntry<int> _capacityMultiplier;

        internal static void Load(string modId)
        {
            try
            {
                ModConfig config = ModHelper.GetConfig(modId);
                _capacityMultiplier = config.Define(
                    "capacity_multiplier",
                    DefaultMultiplier,
                    "初始箱子",
                    () => "箱子容量倍率",
                    MinMultiplier,
                    MaxMultiplier,
                    () => "新建存档时生成的初始箱子内部格子面积 = 玩家主库存栏面积 × 此倍率；只影响之后新建的存档。");
            }
            catch (Exception e)
            {
                _capacityMultiplier = null;
                StartingBoxLog.Warn("config load failed, using default: " + e.Message);
            }
        }

        internal static int CapacityMultiplier
        {
            get
            {
                try
                {
                    if (_capacityMultiplier != null)
                    {
                        int value = _capacityMultiplier.Value;
                        if (value < MinMultiplier)
                        {
                            return MinMultiplier;
                        }
                        if (value > MaxMultiplier)
                        {
                            return MaxMultiplier;
                        }
                        return value;
                    }
                }
                catch (Exception e)
                {
                    StartingBoxLog.Warn("config read failed, using default: " + e.Message);
                }
                return DefaultMultiplier;
            }
        }
    }
}
