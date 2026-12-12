using UnityEngine;

[DisallowMultipleComponent]
public sealed class ListenerCameraController : MonoBehaviour
{
    [SerializeField, Min(0f)] private float moveSpeed = 3f;
    [SerializeField, Min(0f)] private float mouseSensitivity = 2f;

    private SpatialStemPlayer stemPlayer;
    private ConcertHall hall;
    public bool InHall => hall && hall.isActiveAndEnabled;
    private bool balcony;
    private float yaw;
    private float pitch;

    private void OnEnable()
    {
        stemPlayer = FindObjectOfType<SpatialStemPlayer>();
        hall = FindObjectOfType<ConcertHall>();
        Vector3 angles = transform.eulerAngles;
        yaw = angles.y;
        pitch = Mathf.DeltaAngle(0f, angles.x);
    }

    private bool wasSpatialEditing;

    private void Update()
    {
        if (stemPlayer != null && stemPlayer.SpatialEditing)
        {
            wasSpatialEditing = true;
            return;
        }
        if (wasSpatialEditing)
        {
            wasSpatialEditing = false;
            Vector3 angles = transform.eulerAngles;
            yaw = angles.y;
            pitch = Mathf.DeltaAngle(0f, angles.x);
            balcony = transform.position.y > 4.2f && transform.position.z < -19.8f;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (stemPlayer != null)
            {
                stemPlayer.SetClearView(false);
                stemPlayer.MixerOpen = !stemPlayer.MixerOpen;
                Cursor.lockState = stemPlayer.MixerOpen ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = stemPlayer.MixerOpen;
            }
            else ReleaseCursor();
            return;
        }

        if (stemPlayer != null && stemPlayer.MixerOpen) return;

        if (!Application.isFocused) return;

        if (InHall && stemPlayer && Input.GetKeyDown(KeyCode.V))
            stemPlayer.SetClearView(!stemPlayer.ClearView);

        if (InHall && (Input.GetKeyDown(KeyCode.Home) || Input.GetKeyDown(KeyCode.End)))
        {
            balcony = Input.GetKeyDown(KeyCode.End);
            yaw = 0;
            pitch = balcony ? 10 : 0;
            transform.SetPositionAndRotation(balcony ? ConcertHall.Balcony : ConcertHall.FrontSeat,
                Quaternion.Euler(pitch, yaw, 0));
            return;
        }

        if (Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0))
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            yaw += Input.GetAxisRaw("Mouse X") * mouseSensitivity;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * mouseSensitivity, -85f, 85f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        float sideways = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        float forward = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        Vector3 direction = Vector3.ClampMagnitude(new Vector3(sideways, 0f, forward), 1f);
        if (direction == Vector3.zero) return;
        Vector3 next = transform.position + Quaternion.Euler(0f, yaw, 0f) * direction * (moveSpeed * Time.deltaTime);
        transform.position = InHall ? ConcertHall.ListeningPosition(next, balcony) : next;
    }

    private void OnDisable() => ReleaseCursor();

    private static void ReleaseCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
