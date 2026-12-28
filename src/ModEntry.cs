using System;
using System.Reflection;
using UnityEngine;

namespace StartingInventoryBox
{
    // 初始箱子（yuyuan.starting_inventory_box）入口。
    // 启动顺序：ModLoader 先对本程序集 PatchAll（见 Assembly-CSharp.decompiled.cs:263691），
    // 再调用 Init / OnEnable；因此 [HarmonyPatch] 补丁类会在本文件 OnEnable 之前装好。
    public class StartingInventoryBoxMod : IMod
    {
        internal const string ModIdFallback = "yuyuan.starting_inventory_box";
        internal static string ModId = ModIdFallback;

        // 模组停用后补丁仍在链上，靠这个总闸让补丁方法立刻空转。
        internal static bool Active;

        private static GameObject _runnerHost;

        public void Init(ModManifest manifest)
        {
            ModId = manifest != null && !string.IsNullOrEmpty(manifest.ID) ? manifest.ID : ModIdFallback;
        }

        public void OnEnable()
        {
            try
            {
                Active = true;
                StartingBoxConfig.Load(ModId);
                StartingBoxNotice.LoadDontRemind(ModId);
                // 先清各子系统残留状态再补注册，避免上一次启用的队列/冻结记录串到本次。
                FreezeService.Reset();
                FrozenOverlay.Reset();
                StartingBoxes.Reset();
                // InitDirectory 的 Postfix 可能早于 OnEnable；这里补一次注册，已存在则跳过。
                StartingBoxes.EnsureRegistered();

                // 读档成功终点事件：PlayerStore.LoadGame 末尾才触发（Assembly-CSharp.decompiled.cs:122025），
                // 存档缺失提前返回（121906-121911）不会触发；先减后加避免重复启用时重复挂订阅。
                ModHook.OnGameLoadedLate -= StartingBoxes.OnGameLoadedLate;
                ModHook.OnGameLoadedLate += StartingBoxes.OnGameLoadedLate;
                // 卷帘门开启后事件（Assembly-CSharp.decompiled.cs:170067；事件声明 261320）：
                // 延迟到账/柜台展示的物品与机器在这个时点补捕获。
                ModHook.OnShutterOpenedLate -= StartingBoxes.OnShutterOpenedLate;
                ModHook.OnShutterOpenedLate += StartingBoxes.OnShutterOpenedLate;

                if (_runnerHost == null)
                {
                    GameObject host = new GameObject("StartingInventoryBoxRunner");
                    host.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(host);
                    host.AddComponent<NoticeRunner>();
                    _runnerHost = host;
                }

                StartingBoxLog.Log("enabled " + StartingBoxLog.Version());
            }
            catch (Exception e)
            {
                Active = false;
                StartingBoxLog.Error("enable failed: " + e);
            }
        }

        public void OnDisable()
        {
            try
            {
                ModHook.OnGameLoadedLate -= StartingBoxes.OnGameLoadedLate;
                ModHook.OnShutterOpenedLate -= StartingBoxes.OnShutterOpenedLate;
                Active = false;
                // 先清空各子系统状态再拆宿主组件；单个 Reset 失败也必须走到销毁组件。
                try
                {
                    StartingBoxNotice.Reset();
                    StartingBoxes.Reset();
                    FreezeService.Reset();
                    FrozenOverlay.Reset();
                }
                catch (Exception e)
                {
                    StartingBoxLog.Error("disable reset failed: " + e);
                }
                if (_runnerHost != null)
                {
                    _runnerHost.SetActive(false);
                    UnityEngine.Object.Destroy(_runnerHost);
                    _runnerHost = null;
                }
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("disable failed: " + e);
            }
        }
    }

    internal static class StartingBoxLog
    {
        internal static void Log(string message)
        {
            Debug.Log("[初始箱子] " + message);
        }

        internal static void Warn(string message)
        {
            Debug.LogWarning("[初始箱子] " + message);
        }

        internal static void Error(string message)
        {
            Debug.LogError("[初始箱子] " + message);
        }

        // 实机日志自证：打印 dll 里由 manifest.xml 注入的版本号，确认跑的哪份产物。
        internal static string Version()
        {
            try
            {
                AssemblyInformationalVersionAttribute attribute = (AssemblyInformationalVersionAttribute)
                    Attribute.GetCustomAttribute(typeof(StartingBoxLog).Assembly, typeof(AssemblyInformationalVersionAttribute));
                return attribute != null ? attribute.InformationalVersion : "unknown";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[初始箱子] version read failed: " + e.Message);
                return "unknown";
            }
        }
    }
}
