using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace StartingInventoryBox
{
    // 冻结格栅叠加层：在带 STARTING_BOX_FROZEN_TAG 的物品/机器图标下，按占格逐格绘制天蓝半透明矩形。
    // 参考工坊 3849030580（dogface.stolen_item_tint）的 StolenGridGraphic：
    // - 自定义 MaskableGraphic 挂在物品 rotator / fakeRotator 的直接子节点，SetAsFirstSibling() 置于美术图之后；
    // - 每格内缩 1px 画四边形，只用 modifiedShape 的非空格，不新建贴图。
    // 挂点与字段依据（反编译/decomp_vanilla/asm/Assembly-CSharp.decompiled.cs）：
    // - GameItemElement rotator / fakeRotator / background / fakeBackground / handler / isDebugMenu：228494-228512
    // - GameItemElement 构造函数中的节点层级：228516-228556
    // - IsTag(string)：226370；IsDestroyed()：229483；ValidateSelect：228699；ValidatePartialSprite：228670
    // - ApplyAnimationFrame：228679；ToggleBackground：229190；ToggleFakeBackground(bool, Vector4)：229248
    // - UISettings.current.gridSize：247149-247153
    internal static class FrozenOverlay
    {
        internal const string FrozenTag = "STARTING_BOX_FROZEN_TAG";
        private const string NodeName = "StartingBoxFrozenGridTint";

        // 旧版剪影节点名：仅用于停用旧节点，当前代码不再创建。
        private const string LegacyNodeName = "StartingBoxFrozenTint";

        // 天蓝色半透明格栅：R=0.53 G=0.81 B=0.92，基础 alpha=0.42，再乘宿主美术图自身 alpha。
        // 拖拽幽灵沿用同一公式：ToggleFakeBackground 已把美术图 alpha 设为拖拽透明度。
        private const float TintRed = 0.53f;
        private const float TintGreen = 0.81f;
        private const float TintBlue = 0.92f;
        private const float TintAlpha = 0.42f;

        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);

        private const float ScanIntervalSeconds = 0.2f;
        private const int MaxReportedErrors = 3;

        private static readonly HashSet<GameItemElement> _known = new HashSet<GameItemElement>();
        private static readonly List<GameItemElement> _elementBuffer = new List<GameItemElement>();
        private static readonly List<TreeNodeRender> _staleHostBuffer = new List<TreeNodeRender>();
        private static readonly Dictionary<TreeNodeRender, HostState> _hostStates = new Dictionary<TreeNodeRender, HostState>();

        private static float _nextScanTime;
        private static int _reportedErrors;

        // 每个宿主（rotator / fakeRotator）的外观快照：美术图 sprite / alpha / enabled / 激活态、
        // 冻结状态、形状格数据与 gridSize 变化时，0.2 秒扫描即触发 Refresh（调用两个叠加层的 SetVerticesDirty）。
        private struct HostState
        {
            internal int SpriteId;
            internal int Alpha;
            internal bool Enabled;
            internal bool ArtworkActive;
            internal bool HostActive;
            internal bool Frozen;
            internal bool HasShape;
            internal GridShape Shape;
            internal int ShapeSignature;
            internal int GridSize;
        }

        // 由 Harmony 挂点与常驻 Runner 每帧调用；全部失败在方法内降级，不向外抛。
        internal static void Refresh(GameItemElement element)
        {
            if (element == null)
            {
                return;
            }
            try
            {
                if (element.IsDestroyed())
                {
                    // 物品已销毁：丢弃追踪，子节点随宿主一起被 Unity 销毁。
                    Forget(element);
                    return;
                }
                if (element.handler == null)
                {
                    // 已从界面拆除但对象尚未销毁：先隐藏叠加层，再停止追踪。
                    HideElement(element);
                    Forget(element);
                    return;
                }
                if (element.isDebugMenu)
                {
                    // 调试菜单的物品不显示叠加层；同时清掉可能残留的节点并停止追踪。
                    HideElement(element);
                    Forget(element);
                    return;
                }

                // 模组停用后 Harmony 补丁仍在链上（ModEntry.cs 里的总闸约定），所以停用时按「未冻结」处理隐藏叠加层；
                // 元素仍登记到 _known，重新启用后 Tick 能按冻结状态恢复显示。
                bool frozen = StartingInventoryBoxMod.Active && element.IsTag(FrozenTag);
                _known.Add(element);

                GridShape shape = element.modifiedShape;
                int gridSize = UISettings.current != null ? UISettings.current.gridSize : 0;

                // 旧版把剪影节点挂在 background / fakeBackground 下；若同进程仍有残留，先禁用其图片。
                DisableLegacyNode(element.background);
                DisableLegacyNode(element.fakeBackground);

                ApplyHost(element.rotator, element.background, frozen, shape, gridSize);
                ApplyHost(element.fakeRotator, element.fakeBackground, frozen, shape, gridSize);
            }
            catch (Exception e)
            {
                ReportFailure("refresh failed: " + e);
            }
        }

        // 模组停用/重新启用时清空追踪：先把已有叠加层节点藏起来，再清集合，避免停用后残留天蓝色。
        internal static void Reset()
        {
            try
            {
                _elementBuffer.Clear();
                _elementBuffer.AddRange(_known);
                _known.Clear();
                for (int i = 0; i < _elementBuffer.Count; i++)
                {
                    GameItemElement element = _elementBuffer[i];
                    if (element == null || element.IsDestroyed())
                    {
                        continue;
                    }
                    HideElement(element);
                }
                _elementBuffer.Clear();

                _staleHostBuffer.Clear();
                _staleHostBuffer.AddRange(_hostStates.Keys);
                for (int i = 0; i < _staleHostBuffer.Count; i++)
                {
                    HideHost(_staleHostBuffer[i]);
                }
                _staleHostBuffer.Clear();
                _hostStates.Clear();
                _nextScanTime = 0f;
            }
            catch (Exception e)
            {
                _known.Clear();
                _hostStates.Clear();
                _elementBuffer.Clear();
                _staleHostBuffer.Clear();
                ReportFailure("reset failed: " + e);
            }
        }

        // 每帧由 Runner 调用：节流到约 0.2 秒一次，剪掉已销毁/脱离界面的元素，并刷新外观有变化的叠加层。
        internal static void Tick()
        {
            try
            {
                float now = Time.unscaledTime;
                if (now < _nextScanTime)
                {
                    return;
                }
                _nextScanTime = now + ScanIntervalSeconds;

                if (_known.Count > 0)
                {
                    _elementBuffer.Clear();
                    _elementBuffer.AddRange(_known);
                    for (int i = 0; i < _elementBuffer.Count; i++)
                    {
                        GameItemElement element = _elementBuffer[i];
                        if (element == null)
                        {
                            Forget(element);
                            continue;
                        }
                        if (element.IsDestroyed())
                        {
                            // 已销毁的界面元素不再追踪；其宿主节点也会随 handler 一起销毁。
                            Forget(element);
                            continue;
                        }
                        if (element.handler == null)
                        {
                            HideElement(element);
                            Forget(element);
                            continue;
                        }
                        bool frozen = StartingInventoryBoxMod.Active && !element.isDebugMenu && element.IsTag(FrozenTag);
                        GridShape shape = element.modifiedShape;
                        int gridSize = UISettings.current != null ? UISettings.current.gridSize : 0;
                        if (NeedsRefresh(element.rotator, element.background, frozen, shape, gridSize)
                            || NeedsRefresh(element.fakeRotator, element.fakeBackground, frozen, shape, gridSize))
                        {
                            Refresh(element);
                        }
                    }
                    _elementBuffer.Clear();
                }

                PruneHostStates();
            }
            catch (Exception e)
            {
                _elementBuffer.Clear();
                ReportFailure("tick failed: " + e);
            }
        }

        // 按宿主与美术图的 sprite / alpha / enabled / 激活态、冻结状态、形状签名与 gridSize 判断是否需要刷新。
        private static bool NeedsRefresh(TreeNodeRender host, TreeNodeRender artwork, bool frozen, GridShape shape, int gridSize)
        {
            if (host == null)
            {
                return false;
            }
            HostState current = CaptureHost(host, artwork, frozen, shape, gridSize);
            HostState cached;
            if (!_hostStates.TryGetValue(host, out cached))
            {
                return true;
            }
            return !SameState(cached, current);
        }

        // 对一个宿主（rotator 或 fakeRotator）应用或隐藏叠加层。
        private static void ApplyHost(TreeNodeRender host, TreeNodeRender artwork, bool frozen, GridShape shape, int gridSize)
        {
            if (host == null)
            {
                return;
            }
            FrozenGridGraphic graphic = FindGraphic(host);
            Image artworkImage = artwork != null ? artwork.image : null;
            // 只有模组启用且已冻结、形状非空、美术图启用并有透明度时才显示；宿主或美术图不在激活层级时一并隐藏。
            bool show = frozen
                && shape != null
                && gridSize > 0
                && host.gameObject != null
                && host.gameObject.activeInHierarchy
                && artwork != null
                && artwork.gameObject != null
                && artwork.gameObject.activeInHierarchy
                && artworkImage != null
                && artworkImage.enabled
                && artworkImage.color.a > 0f;

            if (!show)
            {
                if (graphic != null && graphic.enabled)
                {
                    graphic.enabled = false;
                }
                RememberHost(host, artwork, frozen, shape, gridSize);
                return;
            }

            if (graphic == null)
            {
                graphic = CreateGraphic(host);
            }
            if (graphic == null)
            {
                return;
            }
            graphic.Display(shape, gridSize, artworkImage.color.a);
            RememberHost(host, artwork, frozen, shape, gridSize);
        }

        // 在宿主 rectTransform 下创建顶层对齐的 MaskableGraphic 子节点，作为第一个子节点置于美术图之后。
        private static FrozenGridGraphic CreateGraphic(TreeNodeRender host)
        {
            RectTransform parent = host != null ? host.rectTransform : null;
            if (parent == null)
            {
                return null;
            }
            GameObject go = new GameObject(NodeName, typeof(RectTransform));
            RectTransform rect = go.GetComponent<RectTransform>();
            if (rect == null)
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }
            rect.SetParent(parent, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = TopLeft;
            rect.anchorMax = TopLeft;
            rect.pivot = TopLeft;
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
            if (host.gameObject != null)
            {
                go.layer = host.gameObject.layer;
            }
            FrozenGridGraphic graphic = go.AddComponent<FrozenGridGraphic>();
            if (graphic == null)
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }
            graphic.raycastTarget = false;
            graphic.enabled = false;
            return graphic;
        }

        // 只按精确名字找宿主 rotator / fakeRotator 的直接子节点，避免和其他模组的叠加层撞名。
        private static FrozenGridGraphic FindGraphic(TreeNodeRender host)
        {
            if (host == null)
            {
                return null;
            }
            RectTransform rect = host.rectTransform;
            if (rect == null || rect.childCount == 0)
            {
                return null;
            }
            Transform child = rect.Find(NodeName);
            if (child == null)
            {
                return null;
            }
            return child.GetComponent<FrozenGridGraphic>();
        }

        private static void HideHost(TreeNodeRender host)
        {
            FrozenGridGraphic graphic = FindGraphic(host);
            if (graphic != null && graphic.enabled)
            {
                graphic.enabled = false;
            }
        }

        private static void HideElement(GameItemElement element)
        {
            if (element == null)
            {
                return;
            }
            HideHost(element.rotator);
            HideHost(element.fakeRotator);
            DisableLegacyNode(element.background);
            DisableLegacyNode(element.fakeBackground);
        }

        // 旧版剪影直接挂在 background / fakeBackground 下，且带 Image/TreeNodeRender；只禁用其图片，不新建此类节点。
        private static void DisableLegacyNode(TreeNodeRender artwork)
        {
            if (artwork == null)
            {
                return;
            }
            RectTransform rect = artwork.rectTransform;
            if (rect == null || rect.childCount == 0)
            {
                return;
            }
            Transform child = rect.Find(LegacyNodeName);
            if (child == null)
            {
                return;
            }
            Image image = child.GetComponent<Image>();
            if (image != null && image.enabled)
            {
                image.enabled = false;
            }
        }

        private static HostState CaptureHost(TreeNodeRender host, TreeNodeRender artwork, bool frozen, GridShape shape, int gridSize)
        {
            HostState state = default(HostState);
            state.Frozen = frozen;
            if (host == null)
            {
                return state;
            }
            state.HostActive = host.gameObject != null && host.gameObject.activeInHierarchy;
            state.ArtworkActive = artwork != null && artwork.gameObject != null && artwork.gameObject.activeInHierarchy;
            Image image = artwork != null ? artwork.image : null;
            if (image != null)
            {
                state.Enabled = image.enabled;
                Sprite sprite = image.sprite;
                state.SpriteId = sprite != null ? sprite.GetInstanceID() : 0;
                state.Alpha = Mathf.RoundToInt(Mathf.Clamp01(image.color.a) * 255f);
            }
            state.HasShape = shape != null;
            state.Shape = shape;
            state.ShapeSignature = FrozenGridGraphic.GetShapeSignature(shape);
            state.GridSize = gridSize;
            return state;
        }

        private static bool SameState(HostState a, HostState b)
        {
            return a.SpriteId == b.SpriteId
                && a.Alpha == b.Alpha
                && a.Enabled == b.Enabled
                && a.ArtworkActive == b.ArtworkActive
                && a.HostActive == b.HostActive
                && a.Frozen == b.Frozen
                && a.HasShape == b.HasShape
                && object.ReferenceEquals(a.Shape, b.Shape)
                && a.ShapeSignature == b.ShapeSignature
                && a.GridSize == b.GridSize;
        }

        private static void RememberHost(TreeNodeRender host, TreeNodeRender artwork, bool frozen, GridShape shape, int gridSize)
        {
            if (host == null)
            {
                return;
            }
            _hostStates[host] = CaptureHost(host, artwork, frozen, shape, gridSize);
        }

        private static void Forget(GameItemElement element)
        {
            if (element == null)
            {
                return;
            }
            _known.Remove(element);
            RemoveHostState(element.rotator);
            RemoveHostState(element.fakeRotator);
            RemoveHostState(element.background);
            RemoveHostState(element.fakeBackground);
        }

        private static void RemoveHostState(TreeNodeRender host)
        {
            if (host == null)
            {
                return;
            }
            _hostStates.Remove(host);
        }

        // 清掉已销毁宿主（Unity 假空键）对应的缓存，防止字典随界面重建无限增长。
        private static void PruneHostStates()
        {
            if (_hostStates.Count == 0)
            {
                return;
            }
            _staleHostBuffer.Clear();
            foreach (TreeNodeRender host in _hostStates.Keys)
            {
                if (host == null)
                {
                    _staleHostBuffer.Add(host);
                }
            }
            for (int i = 0; i < _staleHostBuffer.Count; i++)
            {
                _hostStates.Remove(_staleHostBuffer[i]);
            }
            _staleHostBuffer.Clear();
        }

        // 日志限流：同一运行期最多报 3 次，避免每帧刷屏。
        private static void ReportFailure(string message)
        {
            if (_reportedErrors >= MaxReportedErrors)
            {
                return;
            }
            _reportedErrors++;
            StartingBoxLog.Warn("frozen overlay: " + message);
        }
    }

    // 逐格填充的 UI 图形：只填充 modifiedShape 的非空格，每格四边各内缩 1px。
    // 不新建贴图/精灵，只由 MaskableGraphic 生成顶点；颜色与透明度随美术图 alpha 每次刷新。
    internal sealed class FrozenGridGraphic : MaskableGraphic
    {
        private const float TintRed = 0.53f;
        private const float TintGreen = 0.81f;
        private const float TintBlue = 0.92f;
        private const float TintAlpha = 0.42f;
        private const float CellInset = 1f;

        private GridShape _shape;
        private int _gridSize;
        private int _shapeSignature;

        internal static int GetShapeSignature(GridShape shape)
        {
            if (shape == null)
            {
                return 0;
            }
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + shape.width;
                hash = hash * 31 + shape.height;
                for (int row = 0; row < shape.height; row++)
                {
                    for (int column = 0; column < shape.width; column++)
                    {
                        hash = hash * 31 + shape.GetLocal(column, row);
                    }
                }
                return hash;
            }
        }

        internal void Display(GridShape shape, int cellSize, float artworkOpacity)
        {
            if (shape == null || cellSize <= 0)
            {
                enabled = false;
                return;
            }
            int signature = GetShapeSignature(shape);
            bool geometryChanged = !ReferenceEquals(_shape, shape) || _shapeSignature != signature || _gridSize != cellSize;
            _shape = shape;
            _shapeSignature = signature;
            _gridSize = cellSize;

            Color next = new Color(TintRed, TintGreen, TintBlue, TintAlpha * Mathf.Clamp01(artworkOpacity));
            bool colorChanged = color != next;
            color = next;

            if (geometryChanged)
            {
                rectTransform.sizeDelta = new Vector2(shape.width * cellSize, shape.height * cellSize);
            }
            if (geometryChanged || colorChanged)
            {
                SetVerticesDirty();
            }
            transform.SetAsFirstSibling();
            if (!enabled)
            {
                enabled = true;
            }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_shape == null || _gridSize <= 0)
            {
                return;
            }
            Color32 tint = color;
            for (int row = 0; row < _shape.height; row++)
            {
                for (int column = 0; column < _shape.width; column++)
                {
                    if (_shape.GetLocal(column, row) != 0)
                    {
                        AddCell(mesh, column, row, tint);
                    }
                }
            }
        }

        private void AddCell(VertexHelper mesh, int column, int row, Color32 tint)
        {
            float left = (float)(column * _gridSize) + CellInset;
            float right = (float)((column + 1) * _gridSize) - CellInset;
            float top = (float)(-row * _gridSize) - CellInset;
            float bottom = (float)(-(row + 1) * _gridSize) + CellInset;
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector3(left, bottom, 0f), tint, Vector4.zero);
            mesh.AddVert(new Vector3(left, top, 0f), tint, Vector4.zero);
            mesh.AddVert(new Vector3(right, top, 0f), tint, Vector4.zero);
            mesh.AddVert(new Vector3(right, bottom, 0f), tint, Vector4.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start + 2, start + 3, start);
        }
    }

    // 选中/刷新外观时重绘（ValidateSelect 带可选参数 bool updateBackground = true，见 DCS 228699）。
    [HarmonyPatch(typeof(GameItemElement), "ValidateSelect", new Type[] { typeof(bool) })]
    internal static class FrozenOverlayValidateSelectPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameItemElement __instance)
        {
            FrozenOverlay.Refresh(__instance);
        }
    }

    // 局部 sprite 重设后重绘（DCS 228670，无参数）。
    [HarmonyPatch(typeof(GameItemElement), "ValidatePartialSprite", new Type[] { })]
    internal static class FrozenOverlayValidatePartialSpritePatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameItemElement __instance)
        {
            FrozenOverlay.Refresh(__instance);
        }
    }

    // 动画帧切换后重绘（DCS 228679，参数 Sprite）。
    [HarmonyPatch(typeof(GameItemElement), "ApplyAnimationFrame", new Type[] { typeof(Sprite) })]
    internal static class FrozenOverlayApplyAnimationFramePatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameItemElement __instance)
        {
            FrozenOverlay.Refresh(__instance);
        }
    }

    // 背景底色/显隐切换后重绘（DCS 229190，参数 bool, float, float）。
    [HarmonyPatch(typeof(GameItemElement), "ToggleBackground", new Type[] { typeof(bool), typeof(float), typeof(float) })]
    internal static class FrozenOverlayToggleBackgroundPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameItemElement __instance)
        {
            FrozenOverlay.Refresh(__instance);
        }
    }

    // 拖拽假背景切换后重绘（DCS 229248，只补 (bool, Vector4) 重载；同名的 (bool, float, float) 重载 229298 会转调它）。
    [HarmonyPatch(typeof(GameItemElement), "ToggleFakeBackground", new Type[] { typeof(bool), typeof(Vector4) })]
    internal static class FrozenOverlayToggleFakeBackgroundPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameItemElement __instance)
        {
            FrozenOverlay.Refresh(__instance);
        }
    }
}
