using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Coordinates;
using HarmonyLib;
using Menu.MainMenu.ModeConfig.Scenario.MapGeneration;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Shapez2Performance;

internal static class AsteroidMapPreview
{
    internal const string DisableArgument = "--mlj-perf-original-asteroid-preview";
    private const float RebuildDelay = 0.12f;
    private const int ChunkSize = 64;
    private static readonly Color32[] Pixels = new Color32[ChunkSize * ChunkSize];
    private static readonly ConditionalWeakTable<HUDModeConfigMapPreview, Preview> Previews = new();
    private static readonly ConditionalWeakTable<HUDModeConfigShapeGenerationPreviewDependencies, Atlas> Atlases = new();
    private static readonly ConditionalWeakTable<HUDModeConfigMapPreviewChunk, ChunkImages> Images = new();
    private static readonly ConditionalWeakTable<HUDModeConfigShapeGenerationEntry, Pending> Samples = new();

    internal static void Install(PatchBatch batch)
    {
        Type preview = typeof(HUDModeConfigMapPreview);
        Type chunk = typeof(HUDModeConfigMapPreviewChunk);
        Type entry = typeof(HUDModeConfigShapeGenerationEntry);
        Type patch = typeof(AsteroidMapPreview);
        HarmonyMethod Hook(string name) => new(patch, name);
        MethodInfo update = PatchGuard.RequireMethod(preview, "OnUpdate",
            new[] { typeof(InputDownstreamContext) }, typeof(void));
        PatchGuard.RequireBody(update, "GenerationQueue", "InstantiatedChunks");
        MethodInfo release = PatchGuard.RequireMethod(preview, nameof(HUDModeConfigMapPreview.Clear),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(release, "ReleaseChildViews", "InstantiatedChunkCoordinates");
        MethodInfo releaseChunk = PatchGuard.RequireMethod(chunk, "Clear", Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(releaseChunk, "InstantiatedResources");
        MethodInfo build = PatchGuard.RequireMethod(chunk, nameof(HUDModeConfigMapPreviewChunk.Build),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(build, "Generate", "InstantiatedResources");
        MethodInfo releaseSamples = PatchGuard.RequireMethod(entry, nameof(HUDModeConfigShapeGenerationEntry.Clear),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(releaseSamples, "_Data", "_PreviewDependencies");
        MethodInfo rebuildTextures = PatchGuard.RequireMethod(entry, "RebuildTextures", Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(rebuildTextures, "GenerateClusterShape", "RenderToTexture");
        MethodInfo queueSamples = PatchGuard.RequireMethod(entry, nameof(HUDModeConfigShapeGenerationEntry.RebuildShapeImages),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(queueSamples, "NeedsRebuild");
        MethodInfo queueRebuild = PatchGuard.RequireMethod(preview, nameof(HUDModeConfigMapPreview.Rebuild),
            Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(queueRebuild, "GenerateDependencies", "Clear");
        batch.Patch(update, prefix: Hook(nameof(UpdatePreview)), transpiler: Hook(nameof(SelectNextChunk)));
        batch.Patch(release, postfix: Hook(nameof(ReleasePreview)));
        batch.Patch(releaseChunk, prefix: Hook(nameof(ReleaseChunk)));
        batch.Patch(build, prefix: Hook(nameof(BuildChunk)), postfix: Hook(nameof(TrackStockTexture)));
        batch.Patch(releaseSamples, postfix: Hook(nameof(ReleaseSamples)));
        batch.Patch(rebuildTextures, prefix: Hook(nameof(UpdateSamples)));
        batch.Patch(queueSamples, postfix: Hook(nameof(QueueSamples)));
        batch.Patch(queueRebuild, prefix: Hook(nameof(QueueRebuild)));
    }

    internal static List<HUDModeConfigMapPreview> Detach()
    {
        var active = new List<HUDModeConfigMapPreview>();
        foreach (var pair in Previews.ToArray())
        {
            var view = pair.Key;
            if (view)
            {
                if (view.isActiveAndEnabled)
                    active.Add(view);
                view.Clear();
            }
            else
            {
                ReleasePreview(pair.Key);
            }
        }

        foreach (var pair in Images)
            pair.Value.Dispose();
        Images.Clear();
        Atlases.Clear();
        Samples.Clear();
        return active;
    }

    private static bool QueueRebuild(HUDModeConfigMapPreview __instance, HUDModeConfigShapeGenerationPreviewDependencies? ____Dependencies)
    {
        var preview = Previews.GetOrCreateValue(__instance);
        if (preview.Rebuilding)
            return true;
        preview.Due = ____Dependencies == null ? Time.unscaledTime : Time.unscaledTime + RebuildDelay;
        return false;
    }

    private static bool UpdatePreview(HUDModeConfigMapPreview __instance, ref HUDModeConfigShapeGenerationPreviewDependencies? ____Dependencies,
        GameParameters ____Parameters, GeneralGameSettings ___GeneralSettings)
    {
        if (!Previews.TryGetValue(__instance, out var preview))
            return true;
        if (preview.Atlas.NeedsReset || (____Dependencies != null && !preview.Atlas.MatchesAppearance(____Parameters, ___GeneralSettings)))
            preview.Due ??= Time.unscaledTime;
        if (preview.Due is not { } due)
            return true;
        if (Time.unscaledTime < due)
            return false;
        if (preview.Dependencies != null)
            Atlases.Remove(preview.Dependencies);
        preview.Dependencies = null;
        preview.Rebuilding = true;
        try
        {
            __instance.Rebuild();
            if (preview.Atlas.NeedsReset || !preview.Atlas.MatchesAppearance(____Parameters, ___GeneralSettings))
            {
                preview.Atlas.Dispose();
                preview.Atlas = new Atlas();
            }
            preview.Atlas.SetAppearance(____Parameters, ___GeneralSettings);
            preview.Dependencies = ____Dependencies;
            if (preview.Dependencies != null)
                Atlases.Add(preview.Dependencies, preview.Atlas);
            preview.Due = null;
        }
        finally
        {
            preview.Rebuilding = false;
        }
        return true;
    }

    private static void ReleasePreview(HUDModeConfigMapPreview __instance)
    {
        if (Previews.TryGetValue(__instance, out var preview) && !preview.Rebuilding)
        {
            if (preview.Dependencies != null)
                Atlases.Remove(preview.Dependencies);
            preview.Atlas.Dispose();
            Previews.Remove(__instance);
        }
    }

    private static IEnumerable<CodeInstruction> SelectNextChunk(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        var sort = PatchGuard.RequireMethod(typeof(List<SuperChunkCoordinate>), nameof(List<SuperChunkCoordinate>.Sort),
            new[] { typeof(Comparison<SuperChunkCoordinate>) }, typeof(void));
        var calls = codes.FindAll(code => code.Calls(sort));
        if (calls.Count != 1)
            throw new InvalidOperationException("未匹配地图预览队列的排序指令。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = PatchGuard.RequireOwnedHook(typeof(AsteroidMapPreview), nameof(MoveNearestToFront));
        return codes;
    }

    private static void MoveNearestToFront(List<SuperChunkCoordinate> pending, Comparison<SuperChunkCoordinate> compare)
    {
        int nearest = 0;
        for (int i = 1; i < pending.Count; i++)
        {
            if (compare(pending[i], pending[nearest]) < 0)
                nearest = i;
        }
        (pending[0], pending[nearest]) = (pending[nearest], pending[0]);
    }

    private static bool BuildChunk(HUDModeConfigMapPreviewChunk __instance, RawImage ___UIPreviewImage,
        HUDModeConfigShapeGenerationPreviewDependencies ____Dependencies, SuperChunkCoordinate ____Coordinate,
        GeneralGameSettings ____GeneralSettings)
    {
        ReleaseChunk(__instance);
        if (!Atlases.TryGetValue(____Dependencies, out var atlas) ||
            !Atlas.IsSupported)
            return true;

        Array.Fill(Pixels, new Color32(0, 5, 0, 1));
        var images = new ChunkImages(___UIPreviewImage);
        Images.Add(__instance, images);
        var origin = ____Coordinate.ToOrigin_GC();
        var colors = ____Dependencies.ColorScheme.GetVisualizationScheme(____GeneralSettings.ColorVisualizationScheme);
        bool any = false;
        foreach (var source in ____Dependencies.MapGenerator.Generate(____Coordinate))
        {
            any = true;
            if (source is ShapeResourceClusterData shape)
            {
                var center = shape.Center_GC - origin;
                foreach (var tile in shape.ShapeResources)
                    Paint(center + tile.Offset_LC, new Color32(32, 32, 32, byte.MaxValue));
                if (shape.ShapeResources.Length != 0)
                {
                    var icon = atlas.GetIcon(____Dependencies, shape.ShapeResources[0].Shape);
                    var position = new Vector2(center.x, ChunkSize - center.y - 1) / ChunkSize * 100f - Vector2.one * 50f;
                    images.AddIcon(__instance.transform, icon.Page, icon.Uv, position);
                }
            }
            else if (source is FluidResourceSourceData fluid)
            {
                var center = fluid.Position_GC - origin;
                Color32 color = colors.GetData(fluid.FluidResource).Color;
                foreach (var tile in fluid.Tiles_LC)
                    Paint(center + tile, color);
            }
        }
        if (any)
        {
            images.Map = new Texture2D(ChunkSize, ChunkSize, GraphicsFormat.R8G8B8A8_UNorm, 0,
                TextureCreationFlags.DontInitializePixels) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            images.Map.SetPixels32(Pixels);
            images.Map.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            ___UIPreviewImage.texture = images.Map;
        }
        ___UIPreviewImage.gameObject.SetActive(any);
        return false;
    }

    private static void Paint(ChunkVector tile, Color32 color) => Pixels[tile.x + (ChunkSize - tile.y - 1) * ChunkSize] = color;

    private static void TrackStockTexture(HUDModeConfigMapPreviewChunk __instance, RawImage ___UIPreviewImage)
    {
        if (!Images.TryGetValue(__instance, out _) && ___UIPreviewImage.texture is Texture2D map)
            Images.Add(__instance, new ChunkImages(___UIPreviewImage) { Map = map });
    }

    private static void ReleaseChunk(HUDModeConfigMapPreviewChunk __instance)
    {
        if (!Images.TryGetValue(__instance, out var images))
            return;
        images.Dispose();
        Images.Remove(__instance);
    }

    private static void QueueSamples(HUDModeConfigShapeGenerationEntry __instance) =>
        Samples.GetOrCreateValue(__instance).Due = Time.unscaledTime + RebuildDelay;

    private static bool UpdateSamples(HUDModeConfigShapeGenerationEntry __instance, ref bool ___NeedsRebuild)
    {
        if (Samples.TryGetValue(__instance, out var pending) && pending.Due > Time.unscaledTime)
        {
            ___NeedsRebuild = true;
            return false;
        }
        Samples.Remove(__instance);
        return true;
    }

    private static void ReleaseSamples(HUDModeConfigShapeGenerationEntry __instance) => Samples.Remove(__instance);

    private sealed class Pending
    {
        internal float Due;
    }

    private sealed class Preview
    {
        internal float? Due;
        internal bool Rebuilding;
        internal Atlas Atlas = new();
        internal HUDModeConfigShapeGenerationPreviewDependencies? Dependencies;
    }

    private sealed class ChunkImages : IDisposable
    {
        private readonly Dictionary<RenderTexture, AsteroidPreviewIcons> _icons = new();
        private readonly RawImage _previewImage;
        internal Texture2D? Map;

        internal ChunkImages(RawImage previewImage) => _previewImage = previewImage;

        internal void AddIcon(Transform parent, RenderTexture page, Rect uv, Vector2 position)
        {
            if (!_icons.TryGetValue(page, out var icons))
            {
                icons = new GameObject("Asteroid map icons", typeof(AsteroidPreviewIcons)).GetComponent<AsteroidPreviewIcons>();
                icons.transform.SetParent(parent, false);
                icons.rectTransform.anchorMin = icons.rectTransform.anchorMax = new Vector2(.5f, .5f);
                icons.rectTransform.anchoredPosition = Vector2.zero;
                icons.rectTransform.sizeDelta = Vector2.one * 108f;
#pragma warning disable CS0618 // 与原版预览使用同一套 UI 材质。
                icons.material = Globals.Resources.DefaultUISpriteMaterial.GetMaterialInternal();
#pragma warning restore CS0618
                icons.raycastTarget = false;
                icons.Page = page;
                _icons.Add(page, icons);
            }
            icons.Add(uv, position);
        }

        public void Dispose()
        {
            if (_previewImage && ReferenceEquals(_previewImage.texture, Map))
                _previewImage.texture = null;
            Object.Destroy(Map);
            Map = null;
            foreach (var icons in _icons.Values)
            {
                if (!icons)
                    continue;
                icons.gameObject.SetActive(false);
                Object.Destroy(icons.gameObject);
            }
            _icons.Clear();
        }
    }

    private sealed class Atlas : IDisposable
    {
        private const int IconSize = 48;
        private const int SlotsPerRow = 32;
        private const int PageSize = IconSize * SlotsPerRow;
        private const int SlotsPerPage = SlotsPerRow * SlotsPerRow;
        private const int MaximumIcons = 6 * SlotsPerPage;
        private const float IconBounds = .22f;
        private readonly Dictionary<string, (RenderTexture Page, Rect Uv)> _icons = new(StringComparer.Ordinal);
        private readonly List<RenderTexture> _pages = new();
        private RenderTexture? _iconTarget;
        private CommandBuffer? _commands;
        private ScenarioId _scenario;
        private ColorVisualizationSchemeType _colorScheme;
        internal static bool IsSupported => SystemInfo.maxTextureSize >= PageSize &&
            (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0;
        internal bool NeedsReset => _icons.Count >= MaximumIcons || (_iconTarget != null && !_iconTarget.IsCreated());

        internal bool MatchesAppearance(GameParameters parameters, GeneralGameSettings settings) =>
            _scenario == parameters.ScenarioParameters.ScenarioId && _colorScheme == settings.ColorVisualizationScheme.Value;

        internal void SetAppearance(GameParameters parameters, GeneralGameSettings settings)
        {
            _scenario = parameters.ScenarioParameters.ScenarioId;
            _colorScheme = settings.ColorVisualizationScheme.Value;
        }

        internal (RenderTexture Page, Rect Uv) GetIcon(HUDModeConfigShapeGenerationPreviewDependencies dependencies, ShapeId id)
        {
            var item = dependencies.ShapeRegistry.GetItem(id);
            if (_icons.TryGetValue(item.Definition.Hash, out var icon))
                return icon;
            int slot = _icons.Count % SlotsPerPage;
            if (slot == 0)
                _pages.Add(NewTarget(PageSize, 0));
            _iconTarget ??= NewTarget(IconSize, 24);
            _commands ??= new CommandBuffer { name = "Asteroid map icon" };
            var mesh = dependencies.ShapeItemRenderer.GetDrawData(item, 0).Mesh.GetMeshInternal();
#pragma warning disable CS0618 // 使用原版图标的材质，缩小的仅是地图预览专用纹理。
            var material = Globals.Resources.BeltItemRendererData.ShapeItemRendererData.ShapePreviewMaterial.GetMaterialInternal();
#pragma warning restore CS0618
            _commands.Clear();
            _commands.ClearRenderTarget(true, true, new Color(.02f, .025f, .03f, 0f));
            _commands.DrawMesh(mesh, Matrix4x4.identity, material);
            var previous = RenderTexture.active;
            GL.PushMatrix();
            try
            {
                RenderTexture.active = _iconTarget;
                GL.LoadProjectionMatrix(GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-IconBounds, IconBounds,
                    -IconBounds, IconBounds, -100f, 100f), true));
                GL.modelview = new Matrix4x4(new Vector4(1, 0, 0, 0), new Vector4(0, 0, -1, 0),
                    new Vector4(0, -1, 0, 0), new Vector4(0, 0, 0, 1)) * Matrix4x4.Rotate(Quaternion.Euler(MeshPreviewGenerator.PreviewAngle, 0, 0));
                Graphics.ExecuteCommandBuffer(_commands);
            }
            finally
            {
                RenderTexture.active = previous;
                GL.PopMatrix();
            }
            int x = slot % SlotsPerRow * IconSize;
            int y = slot / SlotsPerRow * IconSize;
            var page = _pages[_pages.Count - 1];
            Graphics.CopyTexture(_iconTarget, 0, 0, 0, 0, IconSize, IconSize, page, 0, 0, x, y);
            icon = (page, new Rect((x + .5f) / PageSize, (y + .5f) / PageSize, (IconSize - 1f) / PageSize, (IconSize - 1f) / PageSize));
            _icons.Add(item.Definition.Hash, icon);
            return icon;
        }

        private static RenderTexture NewTarget(int size, int depth)
        {
            var target = new RenderTexture(size, size, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "Asteroid map preview", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            target.Create();
            return target;
        }

        public void Dispose()
        {
            _commands?.Dispose();
            Object.Destroy(_iconTarget);
            foreach (var page in _pages)
                Object.Destroy(page);
            _commands = null;
            _iconTarget = null;
            _pages.Clear();
            _icons.Clear();
        }
    }
}

internal sealed class AsteroidPreviewIcons : MaskableGraphic
{
    private readonly List<(Rect Uv, Vector2 Position)> _icons = new();
    internal RenderTexture? Page;
    public override Texture mainTexture => Page!;

    internal void Add(Rect uv, Vector2 position)
    {
        _icons.Add((uv, position));
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        const float half = 3.5f;
        foreach (var (uv, pos) in _icons)
        {
            int index = vertices.currentVertCount;
            vertices.AddVert(pos + new Vector2(-half, -half), color, new Vector2(uv.xMin, uv.yMin));
            vertices.AddVert(pos + new Vector2(-half, half), color, new Vector2(uv.xMin, uv.yMax));
            vertices.AddVert(pos + new Vector2(half, half), color, new Vector2(uv.xMax, uv.yMax));
            vertices.AddVert(pos + new Vector2(half, -half), color, new Vector2(uv.xMax, uv.yMin));
            vertices.AddTriangle(index, index + 1, index + 2);
            vertices.AddTriangle(index + 2, index + 3, index);
        }
    }
}
