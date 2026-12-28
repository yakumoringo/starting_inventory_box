using System;
using System.Collections.Generic;
using UnityEngine;

namespace StartingInventoryBox
{
    internal enum NoticeKind
    {
        OldSave,
        Freeze
    }

    // 原版确认框通知队列：老存档提示与新建存档的冻结说明共用同一个 GenericConfirmationUIManager，
    // 由 NoticeRunner 每帧驱动、按帧排队弹出。
    // 历史事故：LoadGame 主线程卡死 157 秒，Time.unscaledTime 直接跳过 60 秒墙钟截止线，
    // NoticeRunner 一帧都没跑到就超时；因此这里的延迟与超时都按「真正跑过的帧数」计算。
    internal static class StartingBoxNotice
    {
        private const string FlagFileName = "notice.txt";
        private const string DontRemindLine = "dont_remind=1";
        // 入队后先等 2 帧，让商店界面与原版确认框完成布局。
        private const int ShowFrameDelay = 2;
        // 600 个实际等待帧（60fps 约 10 秒）；主线程冻结期间没有帧，不会消耗这个预算。
        private const int TimeoutFrames = 600;

        internal const string NoticeBody =
            "当前存档不是新建存档：初始箱子模组不会拦截初始物品，也不会生成「机器初始箱子」和「物品初始箱子」。";
        internal const string FreezeNoticeBody =
            "初始箱子里的物品和机器已进入「冻结」状态：在从箱子取出之前，它们不会参与任何游戏运算（例如机器运转、物品消耗、老化或变质等），并以天蓝色半透明遮罩标示。取出后会解除冻结、恢复正常。";
        internal const string DontRemindButton = "不再提醒";
        internal const string DismissButton = "知道了";

        private static readonly Queue<NoticeKind> _queue = new Queue<NoticeKind>();
        private static bool _dontRemind;
        private static int _showFrame;
        private static int _waitFrames;
        private static bool _timeoutLogged;
        private static bool _missingFieldsLogged;

        internal static void LoadDontRemind(string modId)
        {
            _dontRemind = false;
            try
            {
                string text = ModHelper.ReadModDataFileText(modId, FlagFileName);
                _dontRemind = text != null && text.IndexOf(DontRemindLine, StringComparison.Ordinal) >= 0;
            }
            catch (Exception e)
            {
                StartingBoxLog.Warn("notice flag read failed: " + e.Message);
            }
        }

        internal static void Reset()
        {
            _queue.Clear();
            _showFrame = 0;
            _waitFrames = 0;
            _timeoutLogged = false;
            _missingFieldsLogged = false;
        }

        // ModHook.OnGameLoadedLate（LoadGame 末尾，Assembly-CSharp.decompiled.cs:122025）里调用：
        // 此刻商店 UI 可能还没就绪，所以只入队排期。
        internal static void OnOldSaveLoaded()
        {
            if (!StartingInventoryBoxMod.Active || _dontRemind)
            {
                return;
            }
            Enqueue(NoticeKind.OldSave);
            StartingBoxLog.Log("old save notice queued");
        }

        // 新建存档拦截结束时调用：排一条冻结说明，等确认框就绪后单按钮弹出。
        internal static void ScheduleFreezeNotice()
        {
            if (!StartingInventoryBoxMod.Active)
            {
                return;
            }
            Enqueue(NoticeKind.Freeze);
            StartingBoxLog.Log("freeze notice queued");
        }

        private static void Enqueue(NoticeKind kind)
        {
            // 同一类通知已在队列里时不重复追加。
            if (_queue.Contains(kind))
            {
                return;
            }
            // 只有队列原本为空时才重新排期，避免后到的通知把先到通知的展示帧往后推。
            bool wasEmpty = _queue.Count == 0;
            _queue.Enqueue(kind);
            if (wasEmpty)
            {
                _showFrame = Time.frameCount + ShowFrameDelay;
                _waitFrames = 0;
                _timeoutLogged = false;
                _missingFieldsLogged = false;
            }
        }

        // 由常驻 NoticeRunner 每帧驱动。
        internal static void Tick()
        {
            if (_queue.Count == 0)
            {
                return;
            }
            // 回到主菜单后商店场景对象已销毁：清空队列，避免在主菜单误弹提示。
            if (EmporiumEntry.Instance == null)
            {
                ClearQueue();
                return;
            }
            if (Time.frameCount < _showFrame)
            {
                return;
            }

            // 只有 Update 真跑起来才算 waited frame；主线程冻结期间 frameCount 不走，预算不会被跳过。
            _waitFrames++;
            if (_waitFrames >= TimeoutFrames)
            {
                NoticeKind dropped = _queue.Dequeue();
                if (!_timeoutLogged)
                {
                    _timeoutLogged = true;
                    StartingBoxLog.Warn("notice ui not ready within " + TimeoutFrames + " frames, drop " + KindName(dropped));
                }
                _waitFrames = 0;
                _missingFieldsLogged = false;
                StartNextWait();
                return;
            }

            GenericConfirmationUIManager ui = GenericConfirmationUIManager.Instance;
            // 实例缺失、组件未启用或已有别的确认框开着时只等待，不消耗队列也不覆盖原版对话。
            if (ui == null || !ui.isActiveAndEnabled || ui.panel == null || ui.panel.activeSelf)
            {
                return;
            }
            string missing = MissingFields(ui);
            if (missing.Length > 0)
            {
                if (!_missingFieldsLogged)
                {
                    _missingFieldsLogged = true;
                    StartingBoxLog.Warn("notice ui fields missing:" + missing);
                }
                return;
            }

            NoticeKind kind = _queue.Peek();
            // 排队期间玩家可能已点了「不再提醒」，老存档提示直接跳过。
            if (kind == NoticeKind.OldSave && _dontRemind)
            {
                _queue.Dequeue();
                _waitFrames = 0;
                _missingFieldsLogged = false;
                StartNextWait();
                return;
            }

            _queue.Dequeue();
            try
            {
                Show(kind, ui);
            }
            catch (Exception e)
            {
                // 弹出失败只丢这一条，不原地重试死循环。
                StartingBoxLog.Error("notice show failed (" + KindName(kind) + "): " + e);
            }
            _waitFrames = 0;
            _timeoutLogged = false;
            _missingFieldsLogged = false;
            StartNextWait();
        }

        private static void Show(NoticeKind kind, GenericConfirmationUIManager ui)
        {
            if (kind == NoticeKind.OldSave)
            {
                // 确认键「不再提醒」写持久标记，取消键「知道了」仅关闭本次。
                ui.OpenPanel(NoticeBody, DontRemindButton, DismissButton, MarkDontRemind, null);
                StartingBoxLog.Log("old save notice shown");
                return;
            }
            ui.OpenPanelSingleButton(FreezeNoticeBody, DismissButton, null);
            StartingBoxLog.Log("freeze notice shown");
        }

        // 队列里还有下一条时重新排期；若刚弹出的面板还开着，下一轮 Tick 会被 panel.activeSelf 挡住，
        // 等它关闭后再过 ShowFrameDelay 帧才弹下一条。
        private static void StartNextWait()
        {
            if (_queue.Count > 0)
            {
                _showFrame = Time.frameCount + ShowFrameDelay;
                _waitFrames = 0;
                _timeoutLogged = false;
                return;
            }
            _showFrame = 0;
        }

        private static void ClearQueue()
        {
            _queue.Clear();
            _showFrame = 0;
            _waitFrames = 0;
            _timeoutLogged = false;
            _missingFieldsLogged = false;
        }

        // 原版 OpenPanel / OpenPanelSingleButton 都会直接访问这些字段，缺一个就会空引用。
        private static string MissingFields(GenericConfirmationUIManager ui)
        {
            string missing = "";
            if (ui.bodyTMP == null)
            {
                missing += " bodyTMP";
            }
            if (ui.confirmButtonTMP == null)
            {
                missing += " confirmButtonTMP";
            }
            if (ui.cancelButtonTMP == null)
            {
                missing += " cancelButtonTMP";
            }
            if (ui.cancelButton == null)
            {
                missing += " cancelButton";
            }
            if (ui.confirmationDarkness == null)
            {
                missing += " confirmationDarkness";
            }
            return missing;
        }

        private static string KindName(NoticeKind kind)
        {
            return kind == NoticeKind.OldSave ? "old-save" : "freeze";
        }

        private static void MarkDontRemind()
        {
            _dontRemind = true;
            try
            {
                ModHelper.WriteModDataFileText(StartingInventoryBoxMod.ModId, FlagFileName, DontRemindLine + (char)10);
                StartingBoxLog.Log("dont-remind flag saved");
            }
            catch (Exception e)
            {
                StartingBoxLog.Warn("notice flag write failed: " + e.Message);
            }
        }
    }

    // 常驻宿主组件：模组启用期间跨场景跟随，每帧独立推进通知、延迟销毁、后续捕获与冻结遮罩；
    // 四个子系统分别 try/catch，任何一个出错不拖累同帧其它子系统。
    internal sealed class NoticeRunner : MonoBehaviour
    {
        private void Update()
        {
            try
            {
                StartingBoxNotice.Tick();
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("notice runner failed: " + e);
            }
            try
            {
                StartingBoxes.TickDeferredDestroy();
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("deferred destroy runner failed: " + e);
            }
            try
            {
                StartingBoxes.TickCapture();
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("capture runner failed: " + e);
            }
            try
            {
                FrozenOverlay.Tick();
            }
            catch (Exception e)
            {
                StartingBoxLog.Error("frozen overlay runner failed: " + e);
            }
        }
    }
}
