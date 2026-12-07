using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Shapez2Performance;

internal sealed class SavegameListRendering : MonoBehaviour
{
    internal const string DisableArgument = "--mlj-perf-original-savegame-list";
    private const int MinimumCards = 32;
    private IReadOnlyList<HUDSavegameEntryPrefab>? _entries;
    private ScrollRect? _scroll;
    private Row[]? _rows;
    private Vector2 _viewportSize;
    private Vector2 _contentSize;

    internal static void Install(PatchBatch batch)
    {
        Type type = typeof(HUDMenuPlayState);
        PatchGuard.RequireField(type, "UISavegamesContainer", typeof(RectTransform));
        PatchGuard.RequireField(type, "Savegames", typeof(List<HUDSavegameEntryPrefab>));
        var load = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, "LoadSavegamesList", Type.EmptyTypes, typeof(void)),
            "ClearSavegameList", "DiscoverAllSavegames", "UISavegamesContainer", "set_Entry");
        var clear = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, "ClearSavegameList", Type.EmptyTypes, typeof(void)),
            "Savegames", "ReleaseChildView", "Clear");
        var add = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, "OnSavegameAdded", new[] { typeof(SavegameReference) }, typeof(void)),
            "set_Entry", "SetAsFirstSibling", "Savegames", "Insert");
        var remove = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, "OnSavegameRemoved", new[] { typeof(SavegameReference) }, typeof(void)),
            "Savegames", "Find", "ReleaseChildView", "Remove");
        Type owner = typeof(SavegameListRendering);
        var begin = new HarmonyMethod(PatchGuard.RequireOwnedHook(owner, nameof(BeforeEntriesChange)));
        var end = new HarmonyMethod(PatchGuard.RequireOwnedHook(owner, nameof(AfterEntriesChange)));
        batch.Patch(load, postfix: end);
        batch.Patch(clear, prefix: begin);
        batch.Patch(add, prefix: begin, postfix: end);
        batch.Patch(remove, prefix: begin, postfix: end);
    }

    private static void BeforeEntriesChange(HUDMenuPlayState __instance)
    {
        if (__instance.TryGetComponent<SavegameListRendering>(out var rendering))
        {
            rendering.enabled = false;
            rendering._entries = null;
        }
    }

    private static void AfterEntriesChange(HUDMenuPlayState __instance, RectTransform ___UISavegamesContainer,
        List<HUDSavegameEntryPrefab> ___Savegames)
    {
        if (___Savegames.Count < MinimumCards || !___UISavegamesContainer)
            return;

        var scroll = ___UISavegamesContainer.GetComponentInParent<ScrollRect>(includeInactive: true);
        if (!scroll || scroll.content != ___UISavegamesContainer || !scroll.viewport ||
            !scroll.viewport.TryGetComponent<RectMask2D>(out _) ||
            !___UISavegamesContainer.TryGetComponent<VerticalLayoutGroup>(out var layout) || !layout.childControlHeight)
            return;

        if (!__instance.TryGetComponent<SavegameListRendering>(out var rendering))
            rendering = __instance.gameObject.AddComponent<SavegameListRendering>();
        rendering._entries = ___Savegames;
        rendering._scroll = scroll;
        rendering.enabled = true;
    }

    internal static void Detach()
    {
        foreach (var rendering in FindObjectsByType<SavegameListRendering>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            rendering.enabled = false;
            Destroy(rendering);
        }
    }

    private void OnEnable() => Canvas.preWillRenderCanvases += UpdateVisibleRows;

    private void OnDisable()
    {
        Canvas.preWillRenderCanvases -= UpdateVisibleRows;
        RestoreRows();
    }

    private void RestoreRows()
    {
        if (_rows == null)
            return;

        foreach (var row in _rows)
            row.SetHidden(false);
        _rows = null;
    }

    private void UpdateVisibleRows()
    {
        if (_entries == null || !_scroll || !_scroll.isActiveAndEnabled)
        {
            RestoreRows();
            return;
        }

        var viewport = _scroll.viewport;
        var content = _scroll.content;
        if (!viewport || !content || !viewport.TryGetComponent<RectMask2D>(out var mask) || !mask.isActiveAndEnabled)
        {
            RestoreRows();
            return;
        }

        Rect view = viewport.rect;
        Vector2 viewportSize = view.size;
        Vector2 contentSize = content.rect.size;
        if (viewportSize != _viewportSize || contentSize != _contentSize)
        {
            // 先恢复图形，让原版在当前帧完成新尺寸的布局。
            RestoreRows();
            _viewportSize = viewportSize;
            _contentSize = contentSize;
            return;
        }

        if (_rows == null)
        {
            if (_entries.Count == 0 || viewportSize.y <= 0 || contentSize.y <= viewportSize.y)
                return;

            var rows = new Row[_entries.Count];
            for (int i = 0; i < rows.Length; ++i)
            {
                var entry = _entries[i];
                if (!entry || entry.transform is not RectTransform rect || rect.parent != content ||
                    !entry.TryGetComponent<LayoutElement>(out var layout) || layout.ignoreLayout ||
                    layout.minHeight <= 0 || layout.minHeight != layout.preferredHeight || rect.rect.height != layout.minHeight)
                {
                    enabled = false;
                    return;
                }
                rows[i] = new Row(rect);
            }
            _rows = rows;
        }

        float bottom = view.yMin + Mathf.Min(0, mask.padding.y);
        float top = view.yMax - Mathf.Min(0, mask.padding.w);
        Matrix4x4 toViewport = viewport.worldToLocalMatrix;
        var eventSystem = EventSystem.current;
        var selectedObject = eventSystem ? eventSystem.currentSelectedGameObject : null;
        var selectedRow = selectedObject ? selectedObject.GetComponentInParent<HUDSavegameEntryPrefab>() : null;
        var selectedRect = selectedRow ? selectedRow.transform : null;
        foreach (var row in _rows)
        {
            if (row.Rect)
                row.SetHidden(row.Rect != selectedRect && row.IsOutside(toViewport, bottom, top));
        }
    }

    private sealed class Row
    {
        internal readonly RectTransform Rect;
        private readonly Graphic[] _graphics;
        private readonly Bounds _bounds;
        private readonly bool[] _enabledBeforeHide;
        private bool _hidden;

        internal Row(RectTransform rect)
        {
            Rect = rect;
            _graphics = rect.GetComponentsInChildren<Graphic>(includeInactive: true);
            _enabledBeforeHide = new bool[_graphics.Length];
            _bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(rect, rect);
        }

        internal bool IsOutside(in Matrix4x4 toViewport, float bottom, float top)
        {
            Matrix4x4 matrix = toViewport * Rect.localToWorldMatrix;
            float center = matrix.MultiplyPoint3x4(_bounds.center).y;
            Vector3 extent = _bounds.extents;
            // 保留相邻卡片，覆盖悬停动画、边缘溢出和下一帧的正常滚动。
            float margin = Mathf.Abs(matrix.m10) * extent.x + Mathf.Abs(matrix.m11) * (extent.y + Rect.rect.height) +
                Mathf.Abs(matrix.m12) * extent.z;
            return center + margin < bottom || center - margin > top;
        }

        internal void SetHidden(bool hidden)
        {
            if (hidden == _hidden)
                return;

            _hidden = hidden;
            if (hidden)
            {
                for (int i = 0; i < _graphics.Length; i++)
                    _enabledBeforeHide[i] = _graphics[i] && _graphics[i].enabled;
                foreach (var graphic in _graphics)
                {
                    if (graphic && graphic.enabled)
                        graphic.enabled = false;
                }
                return;
            }

            // 启用 TMP 父组件时也会开启子网格，最后恢复独立禁用的组件。
            for (int i = 0; i < _graphics.Length; i++)
            {
                var graphic = _graphics[i];
                if (_enabledBeforeHide[i] && graphic && !graphic.enabled)
                    graphic.enabled = true;
            }
            for (int i = 0; i < _graphics.Length; i++)
            {
                var graphic = _graphics[i];
                if (!_enabledBeforeHide[i] && graphic && graphic.enabled)
                    graphic.enabled = false;
            }
        }
    }
}
