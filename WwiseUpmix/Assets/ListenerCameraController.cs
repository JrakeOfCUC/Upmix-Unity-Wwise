using UnityEngine;
using static ConcertHall;

[DisallowMultipleComponent]
public sealed class ListenerCameraController : MonoBehaviour
{
    [SerializeField, Min(0f)] private float moveSpeed = 3f;
    [SerializeField, Min(0f)] private float mouseSensitivity = 2f;

    private struct Spot
    {
        public Vector3 ear, aisle;
        public float yaw, pitch;
        public bool balcony;
        public int row, column; // Row zero means walking or the original front reference.
    }

    private SpatialStemPlayer stemPlayer;
    private ConcertHall hall;
    private ListeningAvatar avatar;
    private Camera view;
    private bool thirdPerson, following, wasSpatialEditing;
    private Vector2 travel;
    private bool rising;
    private Spot spot;
    private readonly Spot?[] marks = new Spot?[2];
    private string notice;
    private float noticeUntil;
    public bool InHall => hall && hall.isActiveAndEnabled;

    private void OnEnable()
    {
        stemPlayer = FindObjectOfType<SpatialStemPlayer>();
        hall = FindObjectOfType<ConcertHall>();
        view = GetComponent<Camera>();
        if (hall) avatar = hall.GetComponentInChildren<ListeningAvatar>(true);
        SyncCamera();
    }

    private void SyncCamera()
    {
        spot.ear = transform.position;
        spot.yaw = transform.eulerAngles.y;
        spot.pitch = Mathf.DeltaAngle(0, transform.eulerAngles.x);
    }

    private void Apply()
    {
        transform.SetPositionAndRotation(spot.ear, Quaternion.Euler(spot.pitch, spot.yaw, 0));
    }

    private void Reference(bool upper)
    {
        rising = false;
        spot = new Spot { ear = FrontSeat };
        if (upper)
        {
            spot.balcony = true;
            spot.aisle = new Vector3(0, GalleryFloor + StandingEar, -21.7f);
            Sit(1, GallerySeats / 2);
        }
        else Apply();
    }

    private void Sit(int row, int column)
    {
        rising = false;
        if (spot.row == 0 && !spot.balcony) spot.aisle = spot.ear;
        spot.row = Mathf.Clamp(row, 1, spot.balcony ? 1 : Rows);
        spot.column = Mathf.Clamp(column, 0, (spot.balcony ? GallerySeats : SeatsPerSide * 2) - 1);
        if (spot.balcony)
        {
            spot.ear = Balcony + Vector3.right * GalleryX(spot.column);
            spot.yaw = 0;
            spot.pitch = 10;
        }
        else
        {
            int side = spot.column < SeatsPerSide ? -1 : 1;
            int j = side < 0 ? SeatsPerSide - spot.column - 1 : spot.column - SeatsPerSide;
            spot.ear = new Vector3(side * SeatX(j), (spot.row - 1) * Rise + 1.32f, FirstRow - (spot.row - 1) * Pitch);
            spot.yaw = side * SeatYaw(j);
            spot.pitch = 0;
        }
        Apply();
    }

    private void ToggleSeat()
    {
        if (spot.row != 0)
        {
            spot.row = 0;
            spot.ear = spot.aisle;
            Apply();
            return;
        }
        if (spot.balcony)
        {
            spot.aisle = spot.ear;
            Sit(1, Mathf.RoundToInt(spot.ear.x * GallerySeats / 12.4f) + GallerySeats / 2);
            return;
        }
        if (spot.ear.z > -8.1f) { Notify("请到观众席过道入座"); return; }
        int j = Mathf.Clamp(Mathf.RoundToInt((Mathf.Abs(spot.ear.x) - SeatX(0)) / (SeatX(1) - SeatX(0))), 0, SeatsPerSide - 1);
        Sit(1 + Mathf.RoundToInt((FirstRow - spot.ear.z) / Pitch),
            spot.ear.x < 0 ? SeatsPerSide - 1 - j : SeatsPerSide + j);
    }

    private void Bookmark(int index, bool save)
    {
        if (save) marks[index] = spot;
        else if (marks[index].HasValue) { rising = false; spot = marks[index].Value; Apply(); }
        string label = index == 0 ? "A" : "B";
        Notify(save ? "已记录听音点 " + label : marks[index].HasValue ? "已回到听音点 " + label : "用 Shift + " + (index + 1) + " 记录听音点");
    }

    private void Notify(string text)
    {
        notice = text;
        noticeUntil = Time.unscaledTime + 2;
    }

    private void Move(Vector2 input, float seconds, bool precise)
    {
        if (spot.row != 0) ToggleSeat();
        var delta = Vector2.ClampMagnitude(input, 1) * (moveSpeed * (precise ? .12f : .5f) * seconds);
        Quaternion heading = Quaternion.Euler(0, spot.yaw, 0);
        var next = Walk(spot.ear, heading * new Vector3(delta.x, 0, delta.y), spot.balcony);
        float target = next.y;
        next.y = Mathf.MoveTowards(spot.ear.y, target, 2.1f * seconds);
        rising = next.y != target;
        var local = Quaternion.Inverse(heading) * (next - spot.ear);
        travel = new Vector2(local.x, local.z);
        spot.ear = next;
        Apply();
    }

    private void Update()
    {
        travel = Vector2.zero;
        if (stemPlayer && stemPlayer.SpatialEditing)
        {
            wasSpatialEditing = true;
            return;
        }
        if (wasSpatialEditing)
        {
            wasSpatialEditing = false;
            // The editor is a free camera, and may have flown outside the walkable floor.
            if (InHall) Apply();
            else SyncCamera();
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (stemPlayer)
            {
                stemPlayer.SetClearView(false);
                stemPlayer.MixerOpen = !stemPlayer.MixerOpen;
                Cursor.lockState = stemPlayer.MixerOpen ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = stemPlayer.MixerOpen;
            }
            else ReleaseCursor();
            return;
        }
        if ((stemPlayer && stemPlayer.MixerOpen) || !Application.isFocused) return;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (InHall)
        {
            if (stemPlayer && Input.GetKeyDown(KeyCode.V)) stemPlayer.SetClearView(!stemPlayer.ClearView);
            if (Input.GetKeyDown(KeyCode.C)) thirdPerson = !thirdPerson;
            if (Input.GetKeyDown(KeyCode.Home)) { Reference(false); return; }
            if (Input.GetKeyDown(KeyCode.End)) { Reference(true); return; }
            if (Input.GetKeyDown(KeyCode.Alpha1)) { Bookmark(0, shift); return; }
            if (Input.GetKeyDown(KeyCode.Alpha2)) { Bookmark(1, shift); return; }
            if (Input.GetKeyDown(KeyCode.E)) { ToggleSeat(); return; }
            if (spot.row != 0)
            {
                int dx = (Input.GetKeyDown(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKeyDown(KeyCode.LeftArrow) ? 1 : 0);
                int dz = (Input.GetKeyDown(KeyCode.DownArrow) ? 1 : 0) - (Input.GetKeyDown(KeyCode.UpArrow) ? 1 : 0);
                if (dx != 0 || dz != 0) { Sit(spot.row + dz, spot.column + dx); return; }
            }
        }
        if (Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0))
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            spot.yaw += Input.GetAxisRaw("Mouse X") * mouseSensitivity;
            spot.pitch = Mathf.Clamp(spot.pitch - Input.GetAxisRaw("Mouse Y") * mouseSensitivity, -85f, 85f);
            transform.rotation = Quaternion.Euler(spot.pitch, spot.yaw, 0);
        }
        float x = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        float z = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        if (x == 0 && z == 0 && !rising) return;
        if (InHall) Move(new Vector2(x, z), Time.deltaTime, shift);
        else transform.position += Quaternion.Euler(0, spot.yaw, 0) *
            Vector3.ClampMagnitude(new Vector3(x, 0, z), 1) * (moveSpeed * Time.deltaTime);
    }

    private void LateUpdate()
    {
        if (!InHall || !thirdPerson || !avatar || (stemPlayer && (stemPlayer.SpatialEditing || stemPlayer.ClearView)) ||
            !ListeningAvatar.Follow(view, spot.balcony))
        {
            HideAvatar();
            return;
        }
        following = true;
        avatar.Pose(spot.ear, Floor(spot.ear, spot.balcony), spot.yaw, spot.pitch, spot.row != 0, travel, Time.deltaTime);
    }

    private void HideAvatar()
    {
        if (avatar && avatar.gameObject.activeSelf) avatar.gameObject.SetActive(false);
        if (following && view && !view.orthographic) view.ResetWorldToCameraMatrix();
        following = false;
    }

    private void OnGUI()
    {
        if (!InHall || !stemPlayer || stemPlayer.ClearView || stemPlayer.MixerOpen || stemPlayer.SpatialEditing ||
            Event.current.type != EventType.Repaint) return;
        string zone = spot.balcony ? "后楼座" : spot.ear.z > Lip ? "舞台" : "池座";
        string state = spot.row > 0 ? $"{zone}  {spot.row} 排 {spot.column + 1} 座    方向键换座   E 起身" :
            $"{zone}    WASD 移动   Shift 慢行   E 入座";
        var p = spot.ear;
        GUI.Box(new Rect(12, Screen.height - 78, Mathf.Min(350, Screen.width - 24), 66),
            (Time.unscaledTime < noticeUntil ? notice : state) + $"\n耳位  ({p.x:F2}, {p.y:F2}, {p.z:F2}) m    朝向 {Mathf.Repeat(spot.yaw,360):F0}°" +
            "\nC 换视角    Shift+1/2 记录    1/2 返回");
    }

    private void OnDisable()
    {
        HideAvatar();
        ReleaseCursor();
    }

    private static void ReleaseCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
