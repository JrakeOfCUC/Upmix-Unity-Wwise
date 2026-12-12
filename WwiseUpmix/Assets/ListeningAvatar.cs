using UnityEngine;
using static UnityEngine.Mathf;

// The imported rig is visual only. It never moves the listener or posts audio.
public sealed class ListeningAvatar : MonoBehaviour
{
    [HideInInspector] public Transform jacket, head;
    [HideInInspector] public Transform[] sleeves, arms, thighs, shins, shoes;
    private float phase, stride;
    private static readonly int LeftFoot = Shader.PropertyToID("_AureliaLeftFoot");
    private static readonly int RightFoot = Shader.PropertyToID("_AureliaRightFoot");

    private void OnDisable()
    {
        Shader.SetGlobalVector(LeftFoot, Vector4.zero);
        Shader.SetGlobalVector(RightFoot, Vector4.zero);
    }

    // Move only the render matrix. The camera transform is the native Wwise listener.
    public static bool Follow(Camera camera, bool balcony)
    {
        var t = camera.transform;
        var angles = t.eulerAngles;
        var look = Quaternion.Euler(Clamp(Mathf.DeltaAngle(0, angles.x) + 13, -12, 38), angles.y, 0);
        var focus = t.position - Vector3.up * .35f;
        var offset = look * new Vector3(.52f, .20f, -2.96f);
        float fraction = 1;
        void Limit(float start, float delta, float lo, float hi)
        {
            if (Abs(delta) > .0001f) fraction = Min(fraction, ((delta > 0 ? hi : lo) - start) / delta);
        }
        Limit(focus.x, offset.x, -7.35f, 7.35f);
        Limit(focus.z, offset.z, -22.48f, -.98f);
        Limit(focus.y, offset.y, balcony ? 5.27f : 1.18f, balcony ? 7.9f : 3.63f);
        if (fraction < .28f) return false;
        Vector3 eye = focus + offset * fraction;
        eye.y = Max(eye.y, ConcertHall.Floor(eye, balcony) + 1.21f);
        camera.worldToCameraMatrix = Matrix4x4.Scale(new Vector3(1, 1, -1)) *
            Matrix4x4.TRS(eye, look, Vector3.one).inverse;
        return true;
    }

    public void Pose(Vector3 ear, float floor, float yaw, float pitch, bool seated, Vector2 travel, float dt)
    {
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        transform.SetPositionAndRotation(new Vector3(ear.x, floor, ear.z), Quaternion.Euler(0, yaw, 0));
        float h = ear.y - floor;
        phase = (phase + travel.magnitude * (2 * PI / 1.38f)) % (2 * PI);
        stride = MoveTowards(stride, travel.sqrMagnitude > 0 ? 1 : 0, dt * 8);
        if (seated) stride = 0;
        Vector2 direction = travel.normalized;
        float swing = Sin(phase) * stride;
        float crouch = seated ? 0 : Clamp01((1.6f - h) / .6f);
        Vector3 hip = new Vector3(0, h - .72f - swing * swing * .024f + .04f * crouch,
            seated ? -.045f : -.2f * crouch);
        jacket.localPosition = hip;
        jacket.localRotation = Quaternion.Euler(seated ? 5 : 3 * stride + 17 * crouch, 5 * swing, 0);
        head.localPosition = Vector3.up * h;
        head.localRotation = Quaternion.Euler(Clamp(pitch, -38, 45), 0, 0);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1 : 1;
            var shoulder = hip + jacket.localRotation * new Vector3(side * .208f, .436f, 0);
            var upper = Quaternion.Euler((seated ? -14 : 3 - 21 * crouch) + side * swing * 22, 0, side * 5);
            sleeves[i].SetLocalPositionAndRotation(shoulder, upper);
            arms[i].SetLocalPositionAndRotation(shoulder + upper * (Vector3.down * .294f),
                upper * Quaternion.Euler(seated ? -56 : -16 - 41 * crouch, 0, 0));

            // Solve two equal leg links to plant the support foot without bobbing the ear.
            Vector3 joint = hip + Vector3.right * (side * .095f);
            float lift = Max(0, side * Cos(phase)) * stride;
            Vector3 ankle = new Vector3(side * .108f + .115f * direction.x * side * swing,
                .09f + .106f * lift, seated ? .385f : .27f * direction.y * side * swing);
            Vector3 axis = ankle - joint;
            Vector3 bend = Vector3.ProjectOnPlane(Vector3.forward, axis).normalized;
            Vector3 knee = (joint + ankle) * .5f + bend * Sqrt(Max(0, .437f * .437f - .25f * axis.sqrMagnitude));
            thighs[i].SetLocalPositionAndRotation(joint, Quaternion.FromToRotation(Vector3.down, knee - joint));
            shins[i].SetLocalPositionAndRotation(knee, Quaternion.FromToRotation(Vector3.down, ankle - knee));
            shoes[i].SetLocalPositionAndRotation(ankle, Quaternion.Euler(lift * 14, side * 5, 0));
            var foot = shoes[i].position;
            Shader.SetGlobalVector(i == 0 ? LeftFoot : RightFoot,
                new Vector4(foot.x, floor, foot.z, 1 - lift * .8f));
        }
    }
}
