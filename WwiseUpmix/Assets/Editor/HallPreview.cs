using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class HallPreview
{
    private static void VerifyEmitters(ConcertHall hall)
    {
        var anchors = hall.GetComponentsInChildren<StageSource>();
        if (anchors.Length != 8) throw new InvalidDataException("Incomplete model stage");
        foreach (var anchor in anchors)
        {
            var emitter = GameObject.Find("Spatial Stems/" + anchor.track.Substring("Play_Stem_".Length));
            if (!emitter) throw new InvalidDataException("Missing stem " + anchor.track);
            if (emitter.transform.position != anchor.transform.position)
                throw new InvalidDataException("Editor marker differs from stage model " + anchor.track);
        }
    }

    // Batch-only validation in a disposable scene. Never save the preview camera or hidden markers.
    public static void Render()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException("Use a batch Editor.");
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var camera = Camera.main;
        var hall = Object.FindObjectOfType<ConcertHall>();
        if (!hall || !camera || camera.transform.position != ConcertHall.FrontSeat)
            throw new System.InvalidOperationException("Missing hall or incorrect listener origin.");
        var sections = hall.GetComponentsInChildren<MeshRenderer>();
        var groups = hall.GetComponentsInChildren<LODGroup>();
        if (sections.Length < 8 || groups.Length != ConcertHall.Rows)
            throw new InvalidDataException("Incomplete hall");
        var unique = new System.Collections.Generic.HashSet<Mesh>();
        long triangles = 0, vertices = 0;
        long detailed = 0, distant = 0;
        foreach (var section in sections)
        {
            var mesh = section.GetComponent<MeshFilter>().sharedMesh;
            long count = mesh.GetIndexCount(0) / 3;
            if (section.name != "Far") detailed += count;
            if (section.name != "Near") distant += count;
            if (unique.Add(mesh))
            {
                triangles += count;
                vertices += mesh.vertexCount;
            }
            if (!section.sharedMaterial || ShaderUtil.ShaderHasError(section.sharedMaterial.shader)
                || section.GetComponent<MeshFilter>().sharedMesh.vertexCount == 0)
                throw new InvalidDataException(section.name);
        }
        Debug.Log($"HALL_STATS {SystemInfo.graphicsDeviceName}, {unique.Count} meshes, {triangles} stored tris, {vertices} stored vertices, before culling {distant} to {detailed} tris");
        Directory.CreateDirectory("Logs");
        var target = RenderTexture.GetTemporary(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        camera.targetTexture = target;
        // Synchronize once per burst to include GPU completion without a full-frame download.
        var probe = new Texture2D(1, 1, TextureFormat.RGB24, false);
        void Benchmark(string view)
        {
            const int burst = 16;
            var samples = new double[11];
            for (int i = -2; i < samples.Length; i++)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                for (int j = 0; j < burst; j++) camera.Render();
                RenderTexture.active = target;
                probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                RenderTexture.active = null;
                if (i >= 0) samples[i] = timer.Elapsed.TotalMilliseconds / burst;
            }
            System.Array.Sort(samples);
            Debug.Log($"HALL_STATS {view} median {samples[5]:F3} ms, p90 {samples[9]:F3} ms");
        }
        void Shot(string label)
        {
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply();
            File.WriteAllBytes("Logs/" + label + ".jpg", pixels.EncodeToJPG(93));
            RenderTexture.active = null;
        }
        // Batch preview does not run Start. Keep the editor markers aligned with playback.
        VerifyEmitters(hall);
        Shot("listener");
        Benchmark("listener");
        camera.transform.SetPositionAndRotation(ConcertHall.Balcony, Quaternion.Euler(10, 0, 0));
        Shot("balcony");
        foreach (var item in Object.FindObjectsOfType<SpatialStemLabel>())
            item.gameObject.SetActive(false);
        camera.transform.SetPositionAndRotation(new Vector3(.1f, 2.38f, -10.5f), Quaternion.Euler(8,0,0));
        Shot("model-stage");
        var rig = hall.GetComponentInChildren<ListeningAvatar>(true);
        void ListenerShot(string name, Vector3 ear, float yaw, bool seated, bool upper)
        {
            float pitch = upper ? 10 : 0;
            camera.transform.SetPositionAndRotation(ear, Quaternion.Euler(pitch, yaw, 0));
            rig.Pose(ear, ConcertHall.Floor(ear, upper), yaw, pitch, seated,
                seated || ear == ConcertHall.FrontSeat ? Vector2.zero : Vector2.up * .19f, .2f);
            if (!ListeningAvatar.Follow(camera, upper)) throw new InvalidDataException("No follow view");
            Shot(name);
            camera.ResetWorldToCameraMatrix();
            rig.gameObject.SetActive(false);
        }
        ListenerShot("walking", ConcertHall.Walk(ConcertHall.FrontSeat, Vector3.back * 4, false), 0, false, false);
        ListenerShot("listening", new Vector3(ConcertHall.SeatX(3), 1.32f + 3 * ConcertHall.Rise,
            ConcertHall.FirstRow - 3 * ConcertHall.Pitch), ConcertHall.SeatYaw(3), true, false);
        ListenerShot("upper-seat", ConcertHall.Balcony, 0, true, true);
        ListenerShot("front-reference", ConcertHall.FrontSeat, 0, false, false);
        camera.transform.SetPositionAndRotation(new Vector3(2.7f, 4.89f, -19.38f), Quaternion.Euler(10,-10,0));
        Shot("gallery");
        Benchmark("gallery");
        camera.transform.SetPositionAndRotation(new Vector3(-2.1f, 1.9f, -3.1f), Quaternion.Euler(-5,169,0));
        Shot("stage");
        Benchmark("stage");
        camera.transform.SetPositionAndRotation(new Vector3(-5.62f, 1.8f, -6.05f), Quaternion.Euler(8, 48, 0));
        Shot("piano");
        camera.transform.SetPositionAndRotation(new Vector3(.47f, 1.55f, -14.25f), Quaternion.Euler(18, 43, 0));
        Shot("seats");
        camera.orthographic = true;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.049f, .057f, .072f);
        camera.orthographicSize = 13;
        camera.transform.SetPositionAndRotation(new Vector3(0, 30, -11), Quaternion.Euler(90,0,0));
        Shot("plan");
        camera.targetTexture = null;
        RenderTexture.ReleaseTemporary(target);
        Object.DestroyImmediate(probe);
        Object.DestroyImmediate(pixels);
    }
}
