using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;
using static ConcertHall;

[ScriptedImporter(6, "hallmap")]
public sealed partial class HallMapImporter : ScriptedImporter
{
    [System.Serializable]
    private class Definition { public string name, shader, glow; }

    public override void OnImportAsset(AssetImportContext ctx)
    {
        var spec = JsonUtility.FromJson<Definition>(File.ReadAllText(ctx.assetPath));
        ctx.DependsOnSourceAsset(spec.shader);
        ctx.DependsOnSourceAsset(spec.glow);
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

        Mesh BuildMesh(string label, System.Action build, bool castsOnStage = false, Vector3 pivot = default)
        {
            frame = Matrix4x4.identity;
            build();
            if (castsOnStage) BakeStageOcclusion();
            if (pivot != Vector3.zero)
                for (int i = 0; i < vertices.Count; i++) vertices[i] -= pivot;
            var mesh = new Mesh { name = label, indexFormat = vertices.Count < 65535 ? IndexFormat.UInt16 : IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.SetNormals(normals);
            mesh.Optimize();
            mesh.UploadMeshData(true);
            normals.Clear();
            vertices.Clear();
            colors.Clear();
            indices.Clear();
            ctx.AddObjectToAsset(label, mesh);
            return mesh;
        }

        MeshRenderer Attach(Transform parent, string label, Mesh mesh, Material material)
        {
            var section = new GameObject(label);
            section.transform.SetParent(parent, false);
            section.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = section.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }

        void Section(string label, System.Action build, bool overhead = false, bool castsOnStage = false)
        {
            Attach(root.transform, label, BuildMesh(label, build, castsOnStage), overhead ? canopy : interior);
        }

        BeginBake();
        Section("Parterre", Stalls);
        // Two shared meshes serve all 176 seats. Switch an entire row together to
        // avoid one renderer per seat and keep frustum culling useful near the stage.
        Mesh detailed = BuildMesh("Upholstered row", () => SeatRow(false));
        Mesh distant = BuildMesh("Distant row", () => SeatRow(true));
        for (int i = 0; i < Rows; i++)
        {
            var row = new GameObject($"Row {i + 1:00}");
            row.transform.SetParent(root.transform, false);
            row.transform.localPosition = new Vector3(0, Rise * i + .02f, FirstRow - Pitch * i);
            var group = row.AddComponent<LODGroup>();
            group.SetLODs(new[]
            {
                new LOD(.18f, new Renderer[] { Attach(row.transform, "Near", detailed, interior) }),
                new LOD(0, new Renderer[] { Attach(row.transform, "Far", distant, interior) })
            });
            group.localReferencePoint = new Vector3(0, .5f, 0);
            group.size = 1; // Measure by seat height rather than the width of the row.
        }
        Section("Recital platform", Platform);
        // Bake shadows in hall space, then give each model its own acoustic pivot.
        void Instrument(string label, string role, Vector3 origin, System.Action build)
        {
            var part = Attach(root.transform, label, BuildMesh(label, build, true, origin), interior);
            part.transform.localPosition = origin;
            part.gameObject.AddComponent<StageSource>().track = "Play_Stem_" + role;
        }
        Instrument("Grand piano", "Piano", PianoFrame.MultiplyPoint3x4(new Vector3(-.14f,.93f,.13f)), Piano);
        Instrument("Chamber ensemble", "Other", ChairFrame(0).MultiplyPoint3x4(new Vector3(0,.94f,.28f)), Ensemble);
        Instrument("Lead microphone", "Vocal", LeadMic, () => Microphone(LeadMic, -1));
        Instrument("Harmony microphone", "Harmony", HarmonyMic, () => Microphone(HarmonyMic, 1));
        Instrument("Drum kit", "Drums", DrumKit + Vector3.up * .81f, Drums);
        Instrument("Bass cabinet", "Bass", BassStand + Vector3.up * .49f, () => Cabinet(BassStand, true));
        Instrument("Guitar cabinet", "Guitar", GuitarStand + Vector3.up * .42f, () => Cabinet(GuitarStand, false));
        var backing = new GameObject("Backing track");
        backing.transform.SetParent(root.transform, false);
        backing.transform.localPosition = new Vector3(0, 1.3f, -4.8f);
        backing.AddComponent<StageSource>().track = "Play_Stem_Instrumental";
        Section("Organ case", Organ);
        Section("Acoustic walls", Walls);
        Section("Dress circle", Gallery, true);
        Section("Suspended reflectors", Ceiling, true);
        var glow = new Material(AssetDatabase.LoadAssetAtPath<Shader>(spec.glow)) { name = "Lamp glow" };
        ctx.AddObjectToAsset("glow", glow);
        Attach(root.transform, "Practical lights", BuildMesh("Diffusion", Halos), glow);
        FinishBake(ctx, interior, canopy);
        // Bake the articulated listener once. Left and right limbs share mesh assets.
        var listener = new GameObject("Listener • monitor engineer");
        listener.transform.SetParent(root.transform, false);
        var rig = listener.AddComponent<ListeningAvatar>();
        Transform Part(string label, System.Action build) =>
            Attach(listener.transform, label, BuildMesh(label, build), interior).transform;
        Transform[] Pair(string label, System.Action build)
        {
            var mesh = BuildMesh(label, build);
            return new[] { Attach(listener.transform, label + " L", mesh, interior).transform,
                Attach(listener.transform, label + " R", mesh, interior).transform };
        }
        rig.jacket = Part("Field jacket", Jacket);
        rig.head = Part("Headphones", Headphones);
        rig.sleeves = Pair("Sleeve", Sleeve);
        rig.arms = Pair("Forearm", Forearm);
        rig.thighs = Pair("Trouser", Trouser);
        rig.shins = Pair("Shin", Shin);
        rig.shoes = Pair("Sneaker", Sneaker);
        listener.SetActive(false);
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
    private readonly List<Vector3> normals = new List<Vector3>();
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
        Vector3 normal = frame.MultiplyVector(Vector3.Cross(b - a, d - a).normalized);
        normals.Add(normal); normals.Add(normal); normals.Add(normal); normals.Add(normal);
        colors.Add(c); colors.Add(c); colors.Add(c);
        indices.Add(k); indices.Add(k + 1); indices.Add(k + 2);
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

    // A ring shares vertices across the sweep, with independent normals on the caps.
    // For upholstery the two intermediate rings form a rolled edge.
    private void Round(Color32 c, float x, float y, float z, float w, float h, float depth, float radius,
        int steps = 3, float bevel = 0)
    {
        bool circular = Abs(w - 2 * radius) < .00001f && Abs(depth - w) < .00001f;
        int count = 4 * (circular ? steps : steps + 1);
        int first = vertices.Count;
        int rings = bevel > 0 ? 4 : 2;
        var up = frame.MultiplyVector(Vector3.up);
        void Add(Vector3 point, Vector3 normal)
        {
            vertices.Add(frame.MultiplyPoint3x4(point));
            normals.Add(normal);
            colors.Add(c);
        }
        void Triangle(int a, int b, int d)
        {
            indices.Add(a); indices.Add(b); indices.Add(d);
        }
        for (int i = 0; i < count; i++)
        {
            int quadrant = i / (steps + 1);
            float angle = circular ? i * 2 * PI / count : (quadrant + (i % (steps + 1)) / (float)steps) * PI / 2;
            var radial = new Vector3(Cos(angle), 0, Sin(angle));
            var offset = new Vector3((quadrant == 0 || quadrant == 3 ? 1 : -1) * (w / 2 - radius),
                0, (quadrant < 2 ? 1 : -1) * (depth / 2 - radius));
            Vector3 center = new Vector3(x, y, z) + offset + radial * radius;
            Vector3 side = frame.MultiplyVector(radial);
            Vector3 top = center + Vector3.up * (h / 2);
            Vector3 bottom = center - Vector3.up * (h / 2);
            if (bevel > 0) Add(bottom - radial * bevel, (side - up * 2).normalized);
            Add(bottom + Vector3.up * bevel, side);
            Add(top - Vector3.up * bevel, side);
            if (bevel > 0) Add(top - radial * bevel, (side + up * 2).normalized);
            Add(bottom - radial * bevel, -up);
            Add(top - radial * bevel, up);

            int a = first + i * (rings + 2);
            int b = first + (i + 1) % count * (rings + 2);
            for (int r = 0; r < rings - 1; r++)
            {
                Triangle(a + r, a + r + 1, b + r + 1);
                Triangle(a + r, b + r + 1, b + r);
            }
            if (i == 0 || i == count - 1) continue;
            Triangle(first + rings, a + rings, b + rings);
            Triangle(first + rings + 1, b + rings + 1, a + rings + 1);
        }
    }
}
