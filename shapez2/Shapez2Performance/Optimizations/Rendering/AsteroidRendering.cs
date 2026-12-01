using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Game.Content.Features.Fluids;
using Game.Core.Coordinates;
using HarmonyLib;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class AsteroidRendering
{
    internal const string DisableArgument = "--mlj-perf-original-asteroid-rendering";
    private const int MinimumPatchTiles = 24;
    [ThreadStatic] private static MeshMaterialCombination[]? _shapeDrawData;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(AsteroidRendering);
        MethodInfo shape = PatchGuard.RequireMethod(typeof(SpaceThemeShapeAsteroid),
            nameof(SpaceThemeShapeAsteroid.GenerateShapeAsteroidMesh),
            new[] { typeof(IShapeMapResourceSource), typeof(IShapeAsteroidBuilder) }, typeof(void));
        PatchGuard.RequireBody(shape, "get_DefinitionAtChunks_L", "PushFillerCrossing");
        MethodInfo fluid = PatchGuard.RequireMethod(typeof(SpaceTheme), nameof(SpaceTheme.Draw_FluidResourceSource),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(IFluidMapResourceSource) }, typeof(void));
        PatchGuard.RequireBody(fluid, "get_CachedEntries", "FluidAsteroidMainMesh");
        MethodInfo shapes = PatchGuard.RequireMethod(typeof(SpaceTheme), nameof(SpaceTheme.Draw_ShapeResourceSource),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(IShapeMapResourceSource) }, typeof(void));
        PatchGuard.RequireBody(shapes, "get_DefinitionAtChunks_G", "GenerateShapeAsteroidMesh");
        batch.Patch(shape, prefix: new HarmonyMethod(patch, nameof(BuildShapeMesh)));
        batch.Patch(fluid, prefix: new HarmonyMethod(patch, nameof(DrawFluid)));
        batch.Patch(shapes, transpiler: new HarmonyMethod(patch, nameof(ReuseShapeDrawData)));
    }

    private static bool BuildShapeMesh(IShapeMapResourceSource source, IShapeAsteroidBuilder builder)
    {
        if (source.GetType() != typeof(ShapeMapResourceSource) || source.Chunks_L.Count < MinimumPatchTiles)
            return true;

        var occupied = source.ShapeLookup_G;
        foreach (var (definition, local) in source.DefinitionAtChunks_L)
        {
            var pos = source.Origin_GC + local;
            bool north = occupied.ContainsKey(pos + ChunkVector.North);
            bool east = occupied.ContainsKey(pos + ChunkVector.East);
            bool south = occupied.ContainsKey(pos + ChunkVector.South);
            bool west = occupied.ContainsKey(pos + ChunkVector.West);
            builder.PushResource(local, definition);
            builder.PushPlatform();
            if (south)
                builder.PushFillerEdge(ChunkDirection.South);
            if (east)
                builder.PushFillerEdge(ChunkDirection.East);
            if (south && east && occupied.ContainsKey(pos + ChunkVector.South + ChunkVector.East))
                builder.PushFillerCrossing();

            if (!(north && west))
                PushCorner(builder, OutlineCardinal.NorthWest, north, west, ChunkDirection.North, ChunkDirection.West,
                    north != west && occupied.ContainsKey(pos + ChunkVector.North + ChunkVector.West));
            if (!(east && north))
                PushCorner(builder, OutlineCardinal.NorthEast, east, north, ChunkDirection.East, ChunkDirection.North,
                    east != north && occupied.ContainsKey(pos + ChunkVector.North + ChunkVector.East));
            if (!(south && east))
                PushCorner(builder, OutlineCardinal.SouthEast, south, east, ChunkDirection.South, ChunkDirection.East,
                    south != east && occupied.ContainsKey(pos + ChunkVector.South + ChunkVector.East));
            if (!(west && south))
                PushCorner(builder, OutlineCardinal.SouthWest, west, south, ChunkDirection.West, ChunkDirection.South,
                    west != south && occupied.ContainsKey(pos + ChunkVector.South + ChunkVector.West));
        }
        return false;
    }

    private static void PushCorner(IShapeAsteroidBuilder builder, OutlineCardinal corner, bool right, bool left,
        ChunkDirection rightDirection, ChunkDirection leftDirection, bool diagonal)
    {
        if (!right && !left)
            builder.PushPart(corner, ShapeAsteroidDecorationPart.Convex, rightDirection);
        else if (!right)
            builder.PushPart(corner, diagonal ? ShapeAsteroidDecorationPart.ConcaveRight : ShapeAsteroidDecorationPart.StraightRight, rightDirection);
        else
            builder.PushPart(corner, diagonal ? ShapeAsteroidDecorationPart.ConcaveLeft : ShapeAsteroidDecorationPart.StraightLeft, leftDirection);
    }

    private static IEnumerable<CodeInstruction> ReuseShapeDrawData(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var codes = new List<CodeInstruction>(instructions);
        MethodInfo content = PatchGuard.RequireMethod(typeof(IShapeMapResourceSource), "get_DefinitionAtChunks_G",
            Type.EmptyTypes, typeof(IEnumerable<(ShapeDefinition, GlobalChunkCoordinate)>));
        MethodInfo draw = PatchGuard.RequireMethod(typeof(ISpaceThemeShapeAsteroidVisualization), nameof(ISpaceThemeShapeAsteroidVisualization.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD) }, typeof(void));
        int index = codes.FindIndex(code => code.Calls(content));
        FieldInfo settings = PatchGuard.RequireField(typeof(SpaceTheme), "GraphicSettings", typeof(GraphicSettings));
        if (index < 2 || codes[index - 1].opcode != OpCodes.Ldarg_2 || codes[index - 1].blocks.Count != 0 ||
            !codes[index - 2].Calls(draw))
            throw new InvalidOperationException("未匹配形状矿簇的顶面绘制循环。");
        var stock = generator.DefineLabel();
        var start = codes[index - 1];
        var first = new CodeInstruction(OpCodes.Ldarg_1);
        first.labels.AddRange(start.labels);
        start.labels.Clear();
        start.labels.Add(stock);
        codes.InsertRange(index - 1, new[]
        {
            first, new CodeInstruction(OpCodes.Ldarg_2), new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, settings),
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(AsteroidRendering), nameof(DrawShapes))),
            new CodeInstruction(OpCodes.Brfalse, stock), new CodeInstruction(OpCodes.Ret),
        });
        return codes;
    }

    private static bool DrawShapes(FrameDrawOptionsNoLOD options, IShapeMapResourceSource source, GraphicSettings settings)
    {
        if (source.GetType() != typeof(ShapeMapResourceSource) || source.Chunks_G.Count < MinimumPatchTiles ||
            options.Renderers.BeltItems.ShapeRenderer is not ShapeItemRenderer shapes)
            return false;
#pragma warning disable CS0618 // 该回调沿用原版从当前帧取得主题资源。
        var resources = options.Theme.BaseResources;
#pragma warning restore CS0618
        var scale = resources.ShapeAsteroidShapeScale;
        float height = resources.ShapeAsteroidHeight + resources.ShapeAsteroidShapeOffset;
        var distances = resources.ShapeAsteroidShapeLODsByCameraDistance;
        var quality = settings.BackgroundDetails.Value;
        int lodBias = quality <= GraphicsBackgroundDetails.Minimum ? 3 : quality <= GraphicsBackgroundDetails.Low ? 2 : 0;
        var renderer = options.Renderers.Shapes;
        var drawData = _shapeDrawData ??= new MeshMaterialCombination[4];
        ShapeDefinition? previous = null;
        int valid = 0;
        try
        {
            foreach (var (definition, tile) in source.DefinitionAtChunks_G)
            {
                float3 center = tile.ToCenter_W(height);
                float distance = math.distancesq(center, options.CameraPosition_W);
                if (distance > 4000000f)
                    continue;
                int lod = distances.Length;
                while (!(distance > distances[lod - 1] * distances[lod - 1]) && --lod > 0) { }
                lod = math.min(math.max(0, lod - 2) + lodBias, 3);
                if (!ReferenceEquals(definition, previous))
                {
                    previous = definition;
                    valid = 0;
                }
                int bit = 1 << lod;
                if ((valid & bit) == 0)
                {
                    drawData[lod] = shapes.GetDrawData(definition, lod);
                    valid |= bit;
                }
                renderer.Add(drawData[lod], FastMatrix.TranslateScale(in center, in scale));
            }
        }
        finally
        {
            Array.Clear(drawData, 0, drawData.Length);
        }
        return true;
    }

    private static bool DrawFluid(SpaceTheme __instance, FrameDrawOptionsNoLOD options, IFluidMapResourceSource fluidMapResource,
        GraphicSettings ___GraphicSettings, MaterialPropertyBlock ___FluidResourcesPropertyBlock)
    {
        if (fluidMapResource.GetType() != typeof(FluidMapResourceSource) ||
            fluidMapResource.CachedEntries.Count < MinimumPatchTiles || fluidMapResource.Fluid is not ColorFluid fluid)
            return true;

        float distanceMultiplier = ___GraphicSettings.BackgroundDetails.Value switch
        {
            GraphicsBackgroundDetails.Minimum => 0f,
            GraphicsBackgroundDetails.Low => 0.5f,
            GraphicsBackgroundDetails.Medium => 0.75f,
            GraphicsBackgroundDetails.High => 1f,
            _ => -1f,
        };
        if (distanceMultiplier < 0f)
            return true;

        var resources = __instance.ThemeResources;
        float lodDistance = resources.FluidAsteroidLOD1Distance * distanceMultiplier;
        float decorationDistance = resources.FluidAsteroidDecorationMaxDistance * distanceMultiplier;
        float lodSquared = lodDistance * lodDistance;
        float decorationSquared = decorationDistance * decorationDistance;
        resources.FluidAsteroidMainMesh.TryGet(0, out var nearMesh);
        resources.FluidAsteroidMainMesh.TryGet(1, out var farMesh);
        var scale = new float3(resources.FluidAsteroidScale);
        var appearance = options.ColorVisualization.Current.GetData(fluid);
        bool minimal = ___GraphicSettings.ShaderQuality.Value <= GraphicsShaderQuality.Minimum;
        var material = minimal ? appearance.MapResourceMinimalMaterial : appearance.MapResourceMaterial;
        var renderer = options.Renderers.FluidMapResources;
        var decorationMeshes = resources.FluidAsteroidDecorationMeshes;
        foreach (var entry in fluidMapResource.CachedEntries)
        {
            var center = entry.Chunk_GC.ToCenter_W(resources.FluidCloudHeight + entry.HeightDisplacement * resources.FluidCloudHeightVariation);
            float distanceSquared = math.distancesq(center, options.CameraPosition_W);
            bool near = !(distanceSquared > lodSquared);
            var mesh = near ? nearMesh : farMesh;
            if (mesh != null)
                Draw(mesh, FastMatrix.TranslateScale(in center, in scale));
            if (!entry.IsOuterChunk || !(distanceSquared < decorationSquared))
                continue;
            int index = entry.MeshRngIndex % decorationMeshes.Length;
            if (decorationMeshes[index].TryGet(near ? 0 : 1, out var decoration))
            {
                var rotation = Quaternion.Euler(0f, index % 4 * 90, 0f);
                float sign = index % 1000 / 500 == 1 ? 1f : -1f;
                var decorationScale = new Vector3(scale.x * sign, scale.y, scale.z * sign);
                Draw(decoration, Matrix4x4.TRS((Vector3)center, rotation, decorationScale));
            }
        }
        return false;

        void Draw(IMeshReference mesh, Matrix4x4 matrix)
        {
            if (minimal)
                renderer.Add(mesh, material, matrix);
            else
                renderer.AddWithProperties(mesh, material, matrix, ___FluidResourcesPropertyBlock, default);
        }
    }
}
