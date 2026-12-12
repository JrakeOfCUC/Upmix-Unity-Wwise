using UnityEngine;
using static UnityEngine.Mathf;

public sealed partial class HallMapImporter
{
    private static readonly Color32 Shell = Finish(0xd88035, 4), Trim = Finish(0x303747, 4),
        Knit = Finish(0x222331, 4), Chino = Finish(0x445366, 4), Skin = Finish(0xd79472),
        Foam = Finish(0xe5d4b5), Hair = Finish(0x392424);

    // Cross-sections are (height, lateral radius, depth radius, forward offset).
    private void Loft(Color32 color, params (float y, float w, float d, float z)[] rings)
    {
        const int sides = 24;
        int first = vertices.Count;
        for (int r = 0; r < rings.Length; r++)
        {
            var ring = rings[r];
            var a = rings[Max(0, r - 1)];
            var b = rings[Min(rings.Length - 1, r + 1)];
            for (int i = 0; i < sides; i++)
            {
                float x = Cos(i * 2 * PI / sides), z = Sin(i * 2 * PI / sides);
                var p = new Vector3(x * ring.w, ring.y, ring.z + z * ring.d);
                var slope = new Vector3(x * (b.w - a.w), b.y - a.y, b.z - a.z + z * (b.d - a.d));
                var tangent = new Vector3(-z * ring.w, 0, x * ring.d);
                vertices.Add(frame.MultiplyPoint3x4(p));
                normals.Add(frame.MultiplyVector(Vector3.Cross(slope, tangent).normalized));
                colors.Add(color);
                if (r == 0) continue;
                int u = first + (r - 1) * sides + i, v = first + (r - 1) * sides + (i + 1) % sides;
                indices.Add(u); indices.Add(u + sides); indices.Add(v);
                indices.Add(v); indices.Add(u + sides); indices.Add(v + sides);
            }
        }
        int last = first + (rings.Length - 1) * sides;
        for (int i = 1; i < sides - 1; i++)
        {
            indices.Add(first); indices.Add(first + i); indices.Add(first + i + 1);
            indices.Add(last); indices.Add(last + i + 1); indices.Add(last + i);
        }
    }

    private void Jacket()
    {
        Loft(Chino, (-.095f,.123f,.093f,0), (-.04f,.17f,.118f,0), (.09f,.152f,.096f,0));
        Loft(Shell, (-.025f,.166f,.119f,0), (.04f,.189f,.134f,0), (.09f,.174f,.119f,0),
            (.24f,.171f,.123f,0), (.37f,.206f,.137f,.005f), (.476f,.221f,.114f,0),
            (.52f,.174f,.092f,0), (.56f,.084f,.074f,0));
        Round(Trim, 0,.001f,0,.35f,.044f,.248f,.117f,5,.009f);
        Loft(Trim, (.402f,.204f,.134f,0), (.477f,.223f,.117f,0), (.532f,.14f,.101f,0));
        Round(Knit, 0,.553f,0,.204f,.113f,.19f,.09f,5,.018f);
        // Folded hood, pull tab and a stitched waveform on the back.
        Loft(Shell, (.31f,.044f,.024f,-.13f), (.348f,.119f,.042f,-.136f),
            (.427f,.165f,.068f,-.104f), (.526f,.148f,.101f,-.06f), (.564f,.111f,.09f,-.03f));
        Round(Trim, 0,.34f,-.177f,.017f,.06f,.008f,.004f);
        for (int i = -6; i <= 6; i++)
            Box(Foam, i*.011f,.22f,-.124f + i*i*.00023f,.006f,.014f+.058f*Abs(Cos(i*1.2f))/(1+.26f*Abs(i)),.006f);
        Box(Knit, 0,.232f,.133f,.012f,.405f,.017f);
    }

    private void Headphones()
    {
        Round(Skin, 0,-.115f,0,.116f,.146f,.112f,.054f,5);
        Loft(Skin, (-.119f,.044f,.048f,.043f), (-.096f,.072f,.081f,.024f),
            (-.033f,.09f,.103f,.006f), (.065f,.096f,.106f,0), (.114f,.064f,.085f,0));
        Loft(Hair, (-.077f,.062f,.048f,-.058f), (-.029f,.095f,.086f,-.034f),
            (.058f,.105f,.123f,-.006f), (.119f,.089f,.103f,-.011f), (.144f,.046f,.055f,0));
        Round(Skin, 0,-.024f,.105f,.027f,.041f,.028f,.012f,3,.007f);
        for (int s = -1; s <= 1; s += 2)
        {
            Box(Ink, s*.038f,.002f,.105f,.016f,.009f,.005f);
            frame = Pose(s*.111f,0,0,0,0,90);
            Round(Ink, 0,0,0,.151f,.046f,.124f,.06f,6,.012f);
            Round(Gold, 0,-s*.021f,0,.124f,.014f,.108f,.052f,6,.004f);
            Round(Trim, 0,-s*.03f,0,.117f,.025f,.099f,.049f,6,.011f);
            Round(Pipe, 0,-s*.044f,0,.038f,.005f,.038f,.019f,5);
        }
        for (int i = -9; i <= 9; i++)
        {
            float angle = i * 9.5f;
            frame = Pose(0,.036f,0,0,0,angle);
            Box(Knit, 0,.123f,0,.024f,.017f,.045f);
            Box(Gold, 0,.132f,0,.023f,.003f,.011f);
        }
        frame = Matrix4x4.identity;
    }

    private void Sleeve()
    {
        Loft(Shell, (-.325f,.055f,.061f,0), (-.27f,.072f,.078f,0), (-.208f,.065f,.073f,0),
            (-.063f,.083f,.089f,0), (.021f,.07f,.079f,0), (.061f,.028f,.04f,0));
        Round(Trim,0,-.121f,0,.159f,.049f,.174f,.079f,4,.005f);
    }

    private void Forearm()
    {
        Loft(Shell, (-.241f,.046f,.05f,0), (-.213f,.062f,.068f,0),
            (-.089f,.067f,.071f,0), (-.012f,.068f,.074f,0), (.039f,.04f,.052f,0));
        Round(Trim,0,-.248f,0,.095f,.058f,.098f,.047f,4,.008f);
        Round(Skin,0,-.327f,0,.057f,.146f,.092f,.028f,4,.023f);
    }

    private void Trouser() => Loft(Chino, (-.475f,.053f,.058f,0), (-.414f,.076f,.081f,0),
        (-.31f,.071f,.075f,0), (-.116f,.088f,.106f,0), (.024f,.094f,.114f,0), (.077f,.055f,.073f,0));

    private void Shin()
    {
        Loft(Chino, (-.419f,.052f,.058f,0), (-.346f,.063f,.066f,0), (-.173f,.069f,.078f,-.008f),
            (-.048f,.065f,.071f,0), (.007f,.073f,.078f,0), (.044f,.055f,.058f,0));
        Round(Trim,0,-.373f,0,.128f,.052f,.139f,.064f,4,.009f);
    }

    private void Sneaker()
    {
        Round(Foam,0,-.071f,.054f,.133f,.038f,.27f,.059f,5,.012f);
        Loft(Trim, (-.057f,.066f,.136f,.056f), (-.005f,.061f,.132f,.055f),
            (.023f,.056f,.093f,.018f), (.059f,.054f,.067f,0));
        Box(Shell,0,-.01f,-.073f,.024f,.067f,.012f);
    }
}
