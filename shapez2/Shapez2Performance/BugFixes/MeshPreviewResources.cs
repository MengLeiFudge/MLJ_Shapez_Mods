using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Shapez2Performance;

internal static class MeshPreviewResources
{
    internal const string DisableArgument = "--mlj-perf-original-mesh-preview-resources";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo generate = PatchGuard.RequireMethod(typeof(MeshPreviewGenerator),
            nameof(MeshPreviewGenerator.GenerateMeshPreview),
            new[] { typeof(Mesh), typeof(MaterialReference), typeof(int), typeof(float) }, typeof(Texture2D));
        PatchGuard.RequireMethod(typeof(MeshPreviewGenerator), nameof(MeshPreviewGenerator.ConvertRtToTexture),
            new[] { typeof(RenderTexture) }, typeof(Texture2D));
        PatchGuard.RequireBody(generate, "RenderTexture.GetTemporary", "ConvertRtToTexture",
            "RenderTexture.ReleaseTemporary");

        batch.Patch(generate,
            prefix: new HarmonyMethod(typeof(MeshPreviewResources), nameof(GeneratePreview)) { priority = Priority.Low });
    }

    private static bool GeneratePreview(Mesh mesh, MaterialReference material, int dimensions, float bounds, ref Texture2D __result)
    {
        var target = RenderTexture.GetTemporary(dimensions, dimensions, 24, RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.sRGB, 8, RenderTextureMemoryless.None, VRTextureUsage.None, useDynamicScale: false);
        var previous = RenderTexture.active;
        try
        {
            target.autoGenerateMips = false;
            using (var commands = new CommandBuffer())
            {
                commands.ClearRenderTarget(true, true, new Color(0.02f, 0.025f, 0.03f, 0f));
                commands.DrawMesh(mesh, Matrix4x4.identity, material.GetMaterialInternal(), 0, -1, null);
                try
                {
                    RenderTexture.active = target;
                    GL.LoadProjectionMatrix(GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-bounds, bounds, -bounds, bounds, -100f, 100f), true));
                    GL.modelview = new Matrix4x4(new Vector4(1f, 0f, 0f, 0f), new Vector4(0f, 0f, -1f, 0f),
                        new Vector4(0f, -1f, 0f, 0f), new Vector4(0f, 0f, 0f, 1f)) *
                        Matrix4x4.Rotate(Quaternion.Euler(MeshPreviewGenerator.PreviewAngle, 0f, 0f));
                    Graphics.ExecuteCommandBuffer(commands);
                }
                finally
                {
                    RenderTexture.active = previous;
                }
            }
            __result = MeshPreviewGenerator.ConvertRtToTexture(target);
            return false;
        }
        finally
        {
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
