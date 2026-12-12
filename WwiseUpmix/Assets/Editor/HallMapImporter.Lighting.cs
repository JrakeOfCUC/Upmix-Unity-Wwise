using UnityEditor.AssetImporters;
using UnityEngine;
using System.Collections.Generic;
using static UnityEngine.Mathf;

public sealed partial class HallMapImporter
{
    // Batch small light halos in one depth-tested draw instead of blurring the full screen.
    private readonly List<(Vector3 position, float radius, float intensity)> lamps = new List<(Vector3, float, float)>();

    private void Lamp(float x, float y, float z, float radius, float intensity) =>
        lamps.Add((frame.MultiplyPoint3x4(new Vector3(x, y, z)), radius, intensity));

    private void Halos()
    {
        foreach (var lamp in lamps)
        {
            var p = lamp.position;
            float r = lamp.radius;
            int k = vertices.Count;
            for (int i = 0; i < 4; i++)
            {
                vertices.Add(p);
                normals.Add(new Vector3(i < 2 ? -r : r, i == 0 || i == 3 ? -r : r, 0));
                colors.Add(new Color(1, .55f, .19f, lamp.intensity));
            }
            indices.Add(k); indices.Add(k+1); indices.Add(k+2);
            indices.Add(k); indices.Add(k+2); indices.Add(k+3);
        }
        lamps.Clear();
    }

    // The fixed stage props cast into a 14 x 10 metre atlas. Bake their silhouettes
    // from several points across the lighting bridge, preserving thin legs and stands.
    private const int Width = 896, Height = 640, Samples = 24;
    private byte[] shadow;
    private bool[] covered;

    private void BeginBake()
    {
        lamps.Clear();
        shadow = new byte[Width * Height];
        covered = new bool[shadow.Length];
    }

    private void BakeStageOcclusion()
    {
        var projection = new Vector2[vertices.Count];
        for (int sample = 0; sample < Samples; sample++)
        {
            System.Array.Clear(covered, 0, covered.Length);
            float radius = .39f * Sqrt((sample + .5f) / Samples);
            float angle = 2.4f * sample;
            var slope = new Vector2(radius * Cos(angle) + .066f, radius * Sin(angle) + .26f);
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector3 p = vertices[i];
                projection[i] = 64 * (new Vector2(p.x + 7, p.z + 8) + slope * Max(0, p.y - ConcertHall.StageHeight));
            }
            for (int i = 0; i < indices.Count; i += 3)
                Rasterize(projection[indices[i]], projection[indices[i+1]], projection[indices[i+2]]);
            for (int i = 0; i < covered.Length; i++)
                if (covered[i]) shadow[i]++;
        }
    }

    private void Rasterize(Vector2 a, Vector2 b, Vector2 c)
    {
        Vector2 u = b - a, v = c - a;
        float area = u.x * v.y - u.y * v.x;
        if (area < .0001f) return;
        int left = Max(0, CeilToInt(Min(a.x, Min(b.x, c.x))));
        int right = Min(Width - 1, FloorToInt(Max(a.x, Max(b.x, c.x))));
        int low = Max(0, CeilToInt(Min(a.y, Min(b.y, c.y))));
        int high = Min(Height - 1, FloorToInt(Max(a.y, Max(b.y, c.y))));
        for (int y = low; y <= high; y++)
        for (int x = left; x <= right; x++)
        {
            float s = (x - a.x) * v.y - (y - a.y) * v.x;
            float t = u.x * (y - a.y) - u.y * (x - a.x);
            if (s >= 0 && t >= 0 && s + t <= area) covered[y * Width + x] = true;
        }
    }

    private void FinishBake(AssetImportContext ctx, Material interior, Material canopy)
    {
        Texture2D Texture(string id, int w, int h, byte[] data, TextureWrapMode wrap)
        {
            var texture = new Texture2D(w, h, TextureFormat.R8, true, true)
                { name = id, wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            texture.SetPixelData(data, 0);
            texture.Apply(true, true);
            ctx.AddObjectToAsset(id, texture);
            return texture;
        }
        var visibility = new byte[shadow.Length];
        for (int i = Width + 1; i < visibility.Length - Width - 1; i++)
        {
            int sum = 4 * shadow[i] + shadow[i-1] + shadow[i+1] + shadow[i-Width] + shadow[i+Width];
            visibility[i] = (byte)Min(255, 255 * sum / (Samples * 8));
        }
        var map = Texture("Stage penumbra", Width, Height, visibility, TextureWrapMode.Clamp);
        interior.SetTexture("_StageShadow", map);

        // Periodic, band-limited grain. Mipmaps replace high-frequency fragment noise.
        const int size = 512;
        var grain = new byte[size * size];
        var random = new System.Random(247);
        var lattice = new float[size * size];
        for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)random.NextDouble();
        float Noise(float x, float y, int w, int h)
        {
            x *= w;
            y *= h;
            int ix = FloorToInt(x), iy = FloorToInt(y);
            int l = ix & (w-1), r = (ix+1) & (w-1);
            int bottom = (iy & (h-1)) * size, top = ((iy+1) & (h-1)) * size;
            float t = SmoothStep(0, 1, x - ix);
            return Lerp(Lerp(lattice[bottom+l], lattice[bottom+r], t),
                Lerp(lattice[top+l], lattice[top+r], t), SmoothStep(0, 1, y - iy));
        }
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = x / (float)size, v = y / (float)size;
            u += .023f * Noise(u,v,8,4) + .004f * Noise(u,v,32,8);
            float rings = .5f + .5f * Sin(2 * PI * (u * 86 + Noise(u,v,32,4)));
            float value = .27f * Noise(u,v,32,4) + .28f * Noise(u,v,256,16)
                + .24f * rings + .21f * lattice[y * size + x];
            grain[y * size + x] = (byte)(255 * value);
        }
        var wood = Texture("Quarter sawn grain", size, size, grain, TextureWrapMode.Repeat);
        interior.SetTexture("_Grain", wood);
        canopy.SetTexture("_Grain", wood);
        shadow = null;
        covered = null;
    }
}
