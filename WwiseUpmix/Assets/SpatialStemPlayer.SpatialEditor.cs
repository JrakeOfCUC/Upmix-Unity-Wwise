using System;
using System.Globalization;
using System.IO;
using UnityEngine;

public sealed partial class SpatialStemPlayer
{
    private const int PlaybackMode = 0;
    private const int FirstPersonMode = 1;
    private const int OverviewMode = 2;

    public bool SpatialEditing => editMode != PlaybackMode;

    private int editMode;
    private Camera editCamera;
    private bool editorTools, placingEmitter, resetEditorFocus;
    private float editYaw, editPitch, heldDistance;
    private GameObject heldEmitter;
    private Vector3 firstPersonPosition;
    private Quaternion firstPersonRotation;
    private bool previousOrthographic;
    private float previousOrthographicSize, previousFarClip;
    private string editX, editY, editZ;

    private static void DrawSolidRect(Rect rect, Color tint)
    {
        Color previous = GUI.color;
        GUI.color = tint;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private void EnterEditor()
    {
        editCamera = Camera.main;
        if (editCamera == null || catalog == null) return;
        editYaw = editCamera.transform.eulerAngles.y;
        editPitch = Mathf.DeltaAngle(0f, editCamera.transform.eulerAngles.x);
        selected = -1;
        heldEmitter = null;
        editorTools = false;
        placingEmitter = false;
        switchError = null;
        editMode = FirstPersonMode;
        SetEditCursor(true);
    }

    private static void SetEditCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    private void ExitEditor()
    {
        if (editMode == OverviewMode) RestoreFirstPerson();
        editMode = PlaybackMode;
        heldEmitter = null;
        placingEmitter = false;
        SetEditCursor(false);
    }

    private void EnterOverview()
    {
        if (editMode != FirstPersonMode || editCamera == null) return;
        var cameraTransform = editCamera.transform;
        firstPersonPosition = cameraTransform.position;
        firstPersonRotation = cameraTransform.rotation;
        previousOrthographic = editCamera.orthographic;
        previousOrthographicSize = editCamera.orthographicSize;
        previousFarClip = editCamera.farClipPlane;

        var bounds = new Bounds(firstPersonPosition, Vector3.one * 2f);
        foreach (Renderer item in FindObjectsOfType<Renderer>())
        {
            if (item.enabled && item.gameObject.scene == gameObject.scene &&
                (editCamera.cullingMask & (1 << item.gameObject.layer)) != 0)
                bounds.Encapsulate(item.bounds);
        }
        for (int i = 0; i < stems.Length; i++)
            if (stems[i].emitter != null) bounds.Encapsulate(stems[i].emitter.transform.position);
        if (hallPreset && !DynamicHall)
            for (int i = 0; i < HallReturns.Length; i++)
                bounds.Encapsulate(HallReturns[i].Position);

        float panelFraction = Mathf.Min(0.36f, 310f * InterfaceScale() / Screen.width);
        float aspect = Mathf.Max(0.1f, editCamera.aspect);
        float halfHeight = Mathf.Max(4f, bounds.extents.z * 1.24f,
            bounds.extents.x * 1.24f / (aspect * (1f - panelFraction)));
        float altitude = bounds.max.y + Mathf.Max(10f, halfHeight);
        editCamera.orthographic = true;
        editCamera.orthographicSize = halfHeight;
        editCamera.farClipPlane = Mathf.Max(previousFarClip, altitude - bounds.min.y + 20f);
        // Move only the view. AkGameObj reads the physical camera transform.
        var eye = new Vector3(bounds.center.x + halfHeight * aspect * panelFraction, altitude, bounds.center.z);
        editCamera.worldToCameraMatrix = Matrix4x4.Scale(new Vector3(1, 1, -1)) *
            Matrix4x4.TRS(eye, Quaternion.Euler(90f, 0f, 0f), Vector3.one).inverse;

        heldEmitter = null;
        editorTools = false;
        placingEmitter = false;
        editMode = OverviewMode;
        if (selected >= 0 && selected < stems.Length) SelectEmitter(selected);
        SetEditCursor(false);
    }

    private void RestoreFirstPerson()
    {
        if (editCamera != null)
        {
            editCamera.ResetWorldToCameraMatrix();
            editCamera.transform.SetPositionAndRotation(firstPersonPosition, firstPersonRotation);
            editCamera.orthographic = previousOrthographic;
            editCamera.orthographicSize = previousOrthographicSize;
            editCamera.farClipPlane = previousFarClip;
        }
        editMode = FirstPersonMode;
        placingEmitter = false;
        editorTools = false;
        SetEditCursor(true);
    }

    private void Update()
    {
        UpdateImportService();
        if (editMode == PlaybackMode || editCamera == null || !Application.isFocused) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (editMode == OverviewMode) RestoreFirstPerson();
            else ExitEditor();
            return;
        }
        if (editMode == OverviewMode) return;
        if (Input.GetKeyDown(KeyCode.F1))
        {
            EnterOverview();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Tab))
        {
            editorTools = !editorTools;
            SetEditCursor(!editorTools);
        }
        if (editorTools) return;
        if (Cursor.lockState != CursorLockMode.Locked)
        {
            if (!Input.GetMouseButtonDown(0)) return;
            SetEditCursor(true);
        }

        var cameraTransform = editCamera.transform;
        editYaw += Input.GetAxisRaw("Mouse X") * 2f;
        editPitch = Mathf.Clamp(editPitch - Input.GetAxisRaw("Mouse Y") * 2f, -89f, 89f);
        cameraTransform.rotation = Quaternion.Euler(editPitch, editYaw, 0f);
        Vector3 motion = new Vector3(
            (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
            (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f),
            (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
        float speed = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 8f : 3.5f;
        cameraTransform.position += Quaternion.Euler(0f, editYaw, 0f) * Vector3.ClampMagnitude(motion, 1f) *
            (speed * Time.unscaledDeltaTime);

        if (Input.GetKeyDown(KeyCode.F)) ToggleGrab();
        UpdateGrab(Input.mouseScrollDelta.y);
    }

    private void ToggleGrab()
    {
        if (heldEmitter != null)
        {
            heldEmitter = null;
            return;
        }
        int index = PickEmitter(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), 24f * InterfaceScale());
        if (index >= 0) GrabEmitter(index);
    }

    private int PickEmitter(Vector2 screenPoint, float radius)
    {
        int best = -1;
        float bestDistance = radius * radius;
        float bestDepth = float.PositiveInfinity;
        for (int i = 0; i < stems.Length; i++)
        {
            GameObject emitter = stems[i].emitter;
            if (emitter == null || !emitter.activeInHierarchy) continue;
            Vector3 projected = editCamera.WorldToScreenPoint(emitter.transform.position);
            if (projected.z < editCamera.nearClipPlane || projected.z > editCamera.farClipPlane) continue;
            float distance = ((Vector2)projected - screenPoint).sqrMagnitude;
            if (distance < bestDistance || (distance == bestDistance && projected.z < bestDepth))
            {
                best = i;
                bestDistance = distance;
                bestDepth = projected.z;
            }
        }
        return best;
    }

    private void GrabEmitter(int index)
    {
        selected = index;
        heldEmitter = stems[index].emitter;
        heldDistance = Vector3.Distance(editCamera.transform.position, heldEmitter.transform.position);
    }

    private void UpdateGrab(float scroll)
    {
        if (heldEmitter == null) return;
        stems[selected].anchor = null;
        heldDistance = Mathf.Max(0f, heldDistance + scroll * 0.35f);
        heldEmitter.transform.position = editCamera.transform.position + editCamera.transform.forward * heldDistance;
    }

    private void SelectEmitter(int index)
    {
        selected = index;
        Vector3 position = stems[index].emitter.transform.position;
        editX = position.x.ToString("0.###", CultureInfo.InvariantCulture);
        editY = position.y.ToString("0.###", CultureInfo.InvariantCulture);
        editZ = position.z.ToString("0.###", CultureInfo.InvariantCulture);
        resetEditorFocus = true;
    }

    private void ApplyEmitterPosition()
    {
        var culture = CultureInfo.InvariantCulture;
        const NumberStyles style = NumberStyles.Float;
        if (!float.TryParse(editX, style, culture, out float x) ||
            !float.TryParse(editY, style, culture, out float y) ||
            !float.TryParse(editZ, style, culture, out float z) ||
            float.IsInfinity(new Vector3(x, y, z).sqrMagnitude) ||
            float.IsNaN(new Vector3(x, y, z).sqrMagnitude))
        {
            switchError = "请输入有效的 X、Y、Z 坐标（米）。";
            return;
        }
        stems[selected].anchor = null;
        stems[selected].emitter.transform.position = new Vector3(x, y, z);
        switchError = "位置已更新。";
    }

    private bool CreateEmitter(Vector3 position)
    {
        var template = catalog[sourceTrack];
        if (EventFor(template, layoutSong) == null) return false;
        var entry = new SpatialLayout.Entry
        {
            track = template.eventName,
            sourceSong = layoutSong,
            position = position
        };
        return InstallLayout(
            new SpatialLayout { version = 1, song = layoutSong, objects = new[] { entry } },
            layoutSong, true);
    }

    private void PlaceEmitterOnMap(Vector2 screenPoint)
    {
        float height = defaultLayout.objects[sourceTrack].position.y;
        Ray ray = editCamera.ScreenPointToRay(screenPoint);
        var plane = new Plane(Vector3.up, new Vector3(0f, height, 0f));
        if (!plane.Raycast(ray, out float distance)) return;
        if (CreateEmitter(ray.GetPoint(distance)))
        {
            placingEmitter = false;
            SelectEmitter(stems.Length - 1);
            switchError = "已新建音源。";
        }
    }

    private void RemoveSelectedEmitter()
    {
        if (selected < 0 || selected >= stems.Length) return;
        RemoveTrack(selected);
        selected = -1;
    }

    private void DrawEditor()
    {
        if (resetEditorFocus)
        {
            GUI.FocusControl(null);
            resetEditorFocus = false;
        }

        float scale = InterfaceScale();
        float width = Screen.width / scale;
        float height = Screen.height / scale;
        bool overhead = editMode == OverviewMode;
        var header = new Rect(12, 12, Mathf.Min(width - 24, 660), 68);
        var tools = new Rect(12, 88, Mathf.Min(width - 24, 460), Mathf.Min(540, height - 100));
        var inspector = new Rect(width - 318, height - 256, 306, 244);

        if (overhead) DrawOverviewMarkers(scale);
        else
        {
            Color color = heldEmitter != null ? new Color(1f, 0.78f, 0.35f) : Color.white;
            DrawSolidRect(new Rect(width * 0.5f - 10, height * 0.5f - 1, 20, 2), color);
            DrawSolidRect(new Rect(width * 0.5f - 1, height * 0.5f - 10, 2, 20), color);
        }

        GUILayout.BeginArea(header, GUI.skin.window);
        if (overhead)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("全局编辑   ·   " + SongTitle(layoutSong));
            if (GUILayout.Button(editorTools ? "关闭工具" : "新建 / 预设", GUILayout.Width(100)))
            {
                editorTools = !editorTools;
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("返回第一人称", GUILayout.Width(107)))
            {
                RestoreFirstPerson();
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(placingEmitter ? "点击地图放置音源" : "点击音源编辑位置   ·   Esc 返回第一人称");
        }
        else
        {
            GUILayout.Label("第一人称编辑   ·   " + SongTitle(layoutSong));
            GUILayout.Label(heldEmitter != null
                ? $"已抓取 · {heldDistance:0.00} m   |   滚轮调距 · F 放下"
                : "WASD 移动 · Q/E 升降 · F 抓取 · Tab 工具 · F1 俯视 · Esc 返回");
        }
        GUILayout.EndArea();

        if (editorTools) DrawEditTools(tools, overhead);
        if (overhead && selected >= 0 && selected < stems.Length) DrawPositionInspector(inspector);

        if (!overhead || editMode != OverviewMode || Event.current.type != EventType.MouseDown || Event.current.button != 0)
            return;
        Vector2 mouse = Event.current.mousePosition;
        if (header.Contains(mouse) || (editorTools && tools.Contains(mouse)) ||
            (selected >= 0 && inspector.Contains(mouse))) return;
        var point = new Vector2(mouse.x * scale, Screen.height - mouse.y * scale);
        if (placingEmitter) PlaceEmitterOnMap(point);
        else
        {
            int index = PickEmitter(point, 25f * scale);
            if (index < 0)
            {
                for (int i = stems.Length - 1; i >= 0 && index < 0; i--)
                {
                    if (stems[i].emitter == null || !stems[i].emitter.activeInHierarchy) continue;
                    Vector3 screen = editCamera.WorldToScreenPoint(stems[i].emitter.transform.position);
                    if (screen.z >= editCamera.nearClipPlane && screen.z <= editCamera.farClipPlane &&
                        MarkerLabelRect(screen, scale).Contains(mouse)) index = i;
                }
            }
            if (index >= 0) SelectEmitter(index);
            else selected = -1;
        }
        Event.current.Use();
    }

    private void DrawOverviewMarkers(float scale)
    {
        if (hallPreset && !DynamicHall)
        {
            for (int i = 0; i < HallReturns.Length; i++)
            {
                Vector3 screen = editCamera.WorldToScreenPoint(HallReturns[i].Position);
                if (screen.z < editCamera.nearClipPlane || screen.z > editCamera.farClipPlane) continue;
                Vector2 point = new Vector2(screen.x / scale, (Screen.height - screen.y) / scale);
                Color color = HallReturns[i].Early ? new Color(0.65f, 0.36f, 0.08f) : new Color(0.54f, 0.38f, 0.80f);
                DrawSolidRect(new Rect(point.x - 4f, point.y - 4f, 8f, 8f), color);
                GUI.Box(MarkerLabelRect(screen, scale), HallReturns[i].Name);
            }
        }
        for (int i = 0; i < stems.Length; i++)
        {
            var emitter = stems[i].emitter;
            if (emitter == null || !emitter.activeInHierarchy) continue;
            Vector3 screen = editCamera.WorldToScreenPoint(emitter.transform.position);
            if (screen.z < editCamera.nearClipPlane || screen.z > editCamera.farClipPlane) continue;
            float x = screen.x / scale;
            float y = (Screen.height - screen.y) / scale;
            DrawSolidRect(new Rect(x - 5, y - 5, 10, 10), i == selected
                ? new Color(1f, 0.78f, 0.35f)
                : new Color(0.25f, 0.8f, 0.9f));
            GUI.Box(MarkerLabelRect(screen, scale), sourceMap.Legend[i]);
        }
    }

    private static Rect MarkerLabelRect(Vector3 screen, float scale)
    {
        return new Rect(screen.x / scale + 7, (Screen.height - screen.y) / scale - 11, 96, 22);
    }

    private void DrawEditTools(Rect area, bool overhead)
    {
        GUILayout.BeginArea(area, GUI.skin.window);
        editorScroll = GUILayout.BeginScrollView(editorScroll);
        DrawHallPresetControls();
        if (DrawVenuePresetButtons())
        {
            heldEmitter = null;
            if (overhead && selected >= 0 && selected < stems.Length) SelectEmitter(selected);
        }
        GUILayout.Label(overhead ? "选择分轨，然后在地图上放置" : "选择分轨，在准星前方新建");
        sourceTrack = GUILayout.SelectionGrid(sourceTrack, Array.ConvertAll(catalog, s => s.label), 4);
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && EventFor(catalog[sourceTrack], layoutSong) != null;
        bool create = GUILayout.Button(overhead ? "在地图上放置" : "新建并抓取", GUILayout.Height(28));
        GUI.enabled = enabled;
        if (overhead && placingEmitter && GUILayout.Button("取消放置")) placingEmitter = false;

        if (overhead && stems.Length != 0)
        {
            GUILayout.Label("音源列表");
            int previous = selected;
            int choice = GUILayout.SelectionGrid(selected, sourceMap.Legend, 3);
            if (choice != previous) SelectEmitter(choice);
        }

        GUILayout.Label("空间预设文件（JSON）");
        layoutPath = GUILayout.TextField(layoutPath);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("默认路径")) UpdateLayoutPath();
        if (GUILayout.Button("导出预设")) ExportPreset();
        bool import = GUILayout.Button("导入预设");
        GUILayout.EndHorizontal();
        if (!string.IsNullOrEmpty(switchError)) GUILayout.Label(switchError);
        GUILayout.EndScrollView();
        GUILayout.EndArea();

        if (import)
        {
            ImportPreset();
            if (switchError != null && switchError.StartsWith("已导入", StringComparison.Ordinal))
            {
                heldEmitter = null;
                placingEmitter = false;
                if (overhead && selected >= 0 && selected < stems.Length) SelectEmitter(selected);
                GUIUtility.ExitGUI();
            }
        }
        if (!create) return;
        if (overhead)
        {
            placingEmitter = true;
            editorTools = false;
            GUIUtility.ExitGUI();
            return;
        }
        if (CreateEmitter(editCamera.transform.position + editCamera.transform.forward * 2f))
        {
            GrabEmitter(stems.Length - 1);
            editorTools = false;
            SetEditCursor(true);
            GUIUtility.ExitGUI();
        }
    }

    private void DrawPositionInspector(Rect area)
    {
        GUILayout.BeginArea(area, GUI.skin.window);
        GUILayout.Label("音源位置   ·   " + sourceMap.Legend[selected]);
        GUILayout.Label(stems[selected].anchor ? "已绑定模型 · 手动移动将解除绑定" : "世界坐标（米）");
        editX = DrawCoordinate("X", editX);
        editY = DrawCoordinate("Y", editY);
        editZ = DrawCoordinate("Z", editZ);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("应用位置", GUILayout.Height(27))) ApplyEmitterPosition();
        if (stage.ContainsKey(stems[selected].eventName) && GUILayout.Button("跟随模型", GUILayout.Height(27)))
        {
            BindSource(ref stems[selected], true);
            SelectEmitter(selected);
            ApplyMix();
        }
        if (GUILayout.Button("移除音源", GUILayout.Height(27)))
        {
            RemoveSelectedEmitter();
            GUIUtility.ExitGUI();
        }
        GUILayout.EndHorizontal();
        if (!string.IsNullOrEmpty(switchError)) GUILayout.Label(switchError);
        GUILayout.EndArea();
    }

    private static string DrawCoordinate(string label, string value)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(24));
        string result = GUILayout.TextField(value);
        GUILayout.EndHorizontal();
        return result;
    }

    private void ExportPreset()
    {
        try
        {
            string path = SpatialLayout.ResolvePath(layoutPath, Application.persistentDataPath);
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";
            SpatialLayout preset = CaptureLayout();
            ResolveLayout(preset, layoutSong, false);
            preset.Save(path);
            layoutPath = path;
            switchError = $"已导出 {preset.objects.Length} 个音源 · {Path.GetFileName(path)}";
        }
        catch (Exception ex) { switchError = "导出失败：" + ex.Message; }
    }

    private void ImportPreset()
    {
        try
        {
            string path = SpatialLayout.ResolvePath(layoutPath, Application.persistentDataPath);
            if (!File.Exists(path) && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";
            SpatialLayout preset = SpatialLayout.Load(path);
            if (!InstallLayout(preset, layoutSong, false))
            {
                switchError = "导入失败，保留当前布局：" + switchError;
                return;
            }
            layoutPath = path;
            venuePreset = 0;
            switchError = $"已导入 {preset.objects.Length} 个音源 · {Path.GetFileName(path)}";
        }
        catch (Exception ex) { switchError = "导入失败，保留当前布局：" + ex.Message; }
    }
}
