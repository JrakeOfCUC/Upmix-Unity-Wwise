using UnityEngine;
using static UnityEngine.Mathf;
using static ConcertHall;

public sealed partial class HallMapImporter
{
    private void Microphone(Vector3 mouth, int side)
    {
        float h = mouth.y - StageHeight;
        frame = Pose(mouth.x + side * .56f, StageHeight, mouth.z);
        Round(Ink,0,.018f,0,.37f,.036f,.37f,.185f,7,.01f);
        Round(Lacquer,0,h*.43f,0,.025f,h*.86f,.025f,.0125f);
        Round(Pipe,0,h*.69f,0,.018f,h*.34f,.018f,.009f);
        Round(Ink,0,h*.52f,0,.043f,.084f,.043f,.0215f,5,.008f);
        var start = new Vector3(mouth.x + side * .56f, StageHeight + .86f*h, mouth.z);
        Vector3 boom = mouth - start;
        frame = Matrix4x4.TRS(start, Quaternion.FromToRotation(Vector3.up, boom), Vector3.one);
        Round(Pipe,0,boom.magnitude*.37f,0,.016f,boom.magnitude*1.26f,.016f,.008f);
        Round(Ink,0,-.15f,0,.041f,.112f,.041f,.0205f);
        Round(Ink,0,0,0,.081f,.065f,.081f,.0405f,5,.014f);
        Round(Trim,0,boom.magnitude,0,.062f,.064f,.062f,.031f,6,.013f);
        frame = Pose(mouth.x,mouth.y,mouth.z,0,78);
        Round(Ink,0,-.029f,0,.041f,.18f,.041f,.0205f,6,.006f);
        Round(Gold,0,.026f,0,.047f,.013f,.047f,.0235f);
        Round(Pipe,0,.064f,0,.066f,.069f,.066f,.033f,7,.022f);
        Round(Trim,0,.064f,0,.068f,.005f,.068f,.034f,7);
    }

    private void Cabinet(Vector3 basePoint, bool bass)
    {
        float y = bass ? .49f : .42f, w = bass ? .66f : .72f;
        frame = Pose(basePoint.x,basePoint.y,basePoint.z);
        Round(Ink,0,y,0,w,2*y-.06f,.444f,.036f,5,.02f);
        Round(bass ? Trim : Walnut,0,y,-.215f,w-.034f,2*y-.094f,.036f,.017f);
        Box(Knit,0,y-.035f,-.236f,w-.085f,2*y-.232f,.014f);
        Box(Gold,0,2*y-.124f,-.242f,w-.08f,.061f,.012f);
        for (int i = -2; i <= 2; i++)
        {
            frame = Pose(basePoint.x + i*.076f,basePoint.y+2*y-.124f,basePoint.z-.25f,0,90);
            Round(Ink,0,0,0,.037f,.024f,.037f,.0185f);
            Box(Ivory,0,-.013f,.009f,.003f,.003f,.012f);
        }
        for (int i = 0; i < (bass ? 4 : 1); i++)
        {
            float size = bass ? .262f : .496f;
            frame = Pose(basePoint.x + (bass ? (i%2-.5f)*.285f : 0),
                basePoint.y+y-.035f+(bass ? (i/2-.5f)*.32f : 0),basePoint.z-.245f,0,90);
            Round(Lacquer,0,0,0,size,.018f,size,size/2,10,.005f);
            Round(Trim,0,-.01f,0,size*.85f,.012f,size*.85f,size*.425f,10);
            Round(Ink,0,-.02f,0,size*.38f,.021f,size*.38f,size*.19f,8,.009f);
        }
        frame = Pose(basePoint.x,basePoint.y,basePoint.z);
        for (int i = -19; i <= 19; i++)
            Box(Trim,i*(w-.10f)/38,y-.036f,-.28f,.003f,2*y-.24f,.004f);
        foreach (int s in new[] { -1, 1 })
            Box(Ink,s*.237f,.029f,0,.07f,.058f,.35f);
        Round(Knit,0,2*y-.013f,0,.24f,.047f,.075f,.035f,4,.01f);
    }

    private void Drums()
    {
        var shell = Finish(0x863525, 3);
        void Drum(float x, float y, float z, float d, float h, float tilt)
        {
            frame = Pose(DrumKit.x+x,DrumKit.y+y,DrumKit.z+z,0,tilt);
            Round(shell,0,0,0,d,h,d,d/2,10);
            for (int s = -1; s <= 1; s += 2)
            {
                Round(Pipe,0,s*h/2,0,d+.028f,.032f,d+.028f,d/2+.014f,10,.006f);
                Round(tilt == 90 && s < 0 ? Ink : Foam,0,s*(h/2+.017f),0,d-.016f,.004f,d-.016f,d/2-.008f,10);
            }
            for (int i = 0; i < 8; i++)
                Round(Pipe,Sin(i*PI/4)*d/2,0,Cos(i*PI/4)*d/2,.014f,h,.014f,.007f,2);
        }
        Drum(0,.32f,-.22f,.60f,.47f,90);
        Drum(-.53f,.53f,.02f,.42f,.394f,0);
        Drum(.426f,.67f,.195f,.354f,.157f,0);
        for (int s = -1; s <= 1; s += 2)
        {
            Drum(.178f*s,.79f,-.141f,.321f,.259f,-14);
            var pole = Pose(DrumKit.x + s*.714f,DrumKit.y,DrumKit.z-.298f);
            float h = s < 0 ? 1.23f : 1.09f;
            frame = pole;
            Round(Pipe,0,h/2,0,.021f,h,.021f,.0105f);
            float post = s < 0 ? .34f : .6f;
            Round(Pipe,s < 0 ? .184f : -.288f,post/2,s < 0 ? .318f : .493f,.03f,post,.03f,.015f);
            for (int i = 0; i < 3; i++)
            {
                frame = pole * Pose(0,.214f,0,i*120,46);
                Round(Pipe,0,-.15f,0,.016f,.30f,.016f,.008f);
            }
            frame = pole * Pose(0,h,0,0,-9,-s*11);
            Round(Gold,0,0,0,.478f,.009f,.478f,.239f,12);
            Round(Gold,0,.013f,0,.122f,.034f,.122f,.061f,8,.016f);
            Round(Ink,0,.047f,0,.041f,.052f,.041f,.0205f);
        }
        frame = Pose(DrumKit.x,DrumKit.y,DrumKit.z);
        Round(Pipe,0,.634f,-.2f,.038f,.27f,.038f,.019f);
        Box(Pipe,0,.747f,-.2f,.416f,.021f,.025f);
        Round(Pipe,0,.22f,.51f,.038f,.44f,.038f,.019f);
        Round(Ink,0,.46f,.51f,.35f,.088f,.35f,.175f,7,.024f);
        Round(Pipe,0,.21f,.51f,.036f,.42f,.036f,.018f);
    }
}
