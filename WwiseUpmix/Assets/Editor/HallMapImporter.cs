using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;
using static ConcertHall;

[ScriptedImporter(1, "hallmap")]
public sealed partial class HallMapImporter : ScriptedImporter
{
    [System.Serializable]
    private class Definition { public string name, shader; }

    public override void OnImportAsset(AssetImportContext ctx)
    {
        var spec = JsonUtility.FromJson<Definition>(File.ReadAllText(ctx.assetPath));
        ctx.DependsOnSourceAsset(spec.shader);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(spec.shader);
        if (!shader) throw new System.IO.InvalidDataException(spec.shader);
        var root = new GameObject(spec.name);
        root.AddComponent<ConcertHall>();
        ctx.AddObjectToAsset("hall", root);
        ctx.SetMainObject(root);
        var interior = new Material(shader) { name = "Auditorium" };
        var canopy = new Material(shader) { name = "Overhead" };
        canopy.SetFloat("_Overhead", 1);
        ctx.AddObjectToAsset("finish", interior);
        ctx.AddObjectToAsset("canopy", canopy);

        void Section(string label, System.Action build, bool overhead = false)
        {
            frame = Matrix4x4.identity;
            build();
            var mesh = new Mesh { name = label, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            vertices.Clear();
            colors.Clear();
            indices.Clear();
            ctx.AddObjectToAsset(label, mesh);
            var section = new GameObject(label);
            section.transform.SetParent(root.transform, false);
            section.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = section.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = overhead ? canopy : interior;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        Section("Parterre", Stalls);
        Section("Recital platform", Platform);
        Section("Grand piano", Piano);
        Section("Chamber ensemble", Ensemble);
        Section("Organ case", Organ);
        Section("Acoustic walls", Walls);
        Section("Dress circle", Gallery, true);
        Section("Suspended reflectors", Ceiling, true);
    }

    // Vertex RGB stores the finish in sRGB. Alpha selects its response in HallInterior.
    private static Color32 Finish(int rgb, byte kind = 0) =>
        new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, kind);

    private static readonly Color32 Oak = Finish(0xbd7747, 1), Maple = Finish(0xe4ad76, 1),
        Walnut = Finish(0x72412b, 1), Rosewood = Finish(0x44241e, 1), Gold = Finish(0xf2b961, 2),
        Pipe = Finish(0xc7b9a6, 2), Ink = Finish(0x19151a), Lacquer = Finish(0x17151a, 3),
        Velvet = Finish(0x9d2435, 4), Carpet = Finish(0x542027, 4), Light = Finish(0xffda91, 5),
        Ivory = Finish(0xffebcf);

    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Color32> colors = new List<Color32>();
    private readonly List<int> indices = new List<int>();
    private Matrix4x4 frame;
    private static Matrix4x4 Pose(float x, float y, float z, float yaw = 0, float pitch = 0, float roll = 0) =>
        Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, roll), Vector3.one);

    private void Face(Color32 c, Vector3 a, Vector3 b, Vector3 d, Vector3 e)
    {
        int k = vertices.Count;
        vertices.Add(frame.MultiplyPoint3x4(a));
        vertices.Add(frame.MultiplyPoint3x4(b));
        vertices.Add(frame.MultiplyPoint3x4(d));
        colors.Add(c); colors.Add(c); colors.Add(c);
        indices.Add(k); indices.Add(k + 1); indices.Add(k + 2);
        if (a == e) return;
        vertices.Add(frame.MultiplyPoint3x4(e));
        colors.Add(c);
        indices.Add(k); indices.Add(k + 2); indices.Add(k + 3);
    }

    private void Box(Color32 c, float x, float y, float z, float w, float h, float depth)
    {
        var p = new Vector3(x - w / 2, y - h / 2, z - depth / 2);
        var u = Vector3.right * w;
        var v = Vector3.up * h;
        var t = Vector3.forward * depth;
        var q = p + u + v + t;
        Face(c, p, p + v, p + v + u, p + u);
        Face(c, p, p + t, p + v + t, p + v);
        Face(c, p, p + u, p + u + t, p + t);
        Face(c, q, q - u, q - u - v, q - v);
        Face(c, q, q - v, q - v - t, q - t);
        Face(c, q, q - t, q - u - t, q - u);
    }

    // Rounded rectangular cross section, also used for the cylindrical organ pipes.
    private void Round(Color32 c, float x, float y, float z, float w, float h, float depth, float radius, int steps = 3)
    {
        var bottom = new Vector3(x, y - h / 2, z);
        var up = Vector3.up * h;
        Vector3 prev = default;
        int count = 4 * (steps + 1);
        for (int i = 0; i <= count; i++)
        {
            int quadrant = i % count / (steps + 1);
            float a = (quadrant + (i % (steps + 1)) / (float)steps) * PI / 2;
            var next = bottom + new Vector3(
                (quadrant == 0 || quadrant == 3 ? 1 : -1) * (w / 2 - radius) + Cos(a) * radius,
                0, (quadrant < 2 ? 1 : -1) * (depth / 2 - radius) + Sin(a) * radius);
            if (i > 0 && (prev - next).sqrMagnitude > .0000001f)
            {
                Face(c, prev, prev + up, next + up, next);
                Face(c, bottom + up, next + up, prev + up, bottom + up);
                Face(c, bottom, prev, next, bottom);
            }
            prev = next;
        }
    }
}
