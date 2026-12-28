using HarmonyLib;

namespace StartingInventoryBox
{
    // 新建存档：InitialSave 只在 EmporiumEntry.Start 的新存档分支被调用
    // （Assembly-CSharp.decompiled.cs:247751-247758）。在它写第一份存档前拦截初始物品并装箱。
    [HarmonyPatch(typeof(PlayerStore), "InitialSave")]
    internal static class InitialSavePatch
    {
        private static void Prefix()
        {
            StartingBoxes.InterceptStartingItems();
        }
    }

    // 读取已有存档不再用 LoadGame Postfix：改用原版读档成功终点事件 ModHook.OnGameLoadedLate
    // （PlayerStore.LoadGame 末尾触发，Assembly-CSharp.decompiled.cs:122025；存档文件缺失时
    // 121906-121911 提前返回不会触发；事件声明 261316，触发实现 261578-261581）。
    // 订阅与退订在 StartingInventoryBoxMod.OnEnable / OnDisable 里完成，见 ModEntry.cs。

    // 模组物品目录：游戏在 Directory<T>.Awake 里调用 InitDirectory。
    // 注册两个箱子的工厂，保证读档时 DirectoryMaster.Item(identifier) 能重建箱子
    // （存档按 identifier 重建物品：Assembly-CSharp.decompiled.cs:255310-255349）。
    [HarmonyPatch(typeof(ModItemDirectory), "InitDirectory")]
    internal static class ModItemDirectoryPatch
    {
        private static void Postfix(ModItemDirectory __instance)
        {
            StartingBoxes.RegisterFactories(__instance);
        }
    }
}
