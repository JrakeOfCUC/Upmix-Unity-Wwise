using UnityEngine;
using static UnityEngine.Mathf;
using static ConcertHall;

public sealed partial class HallMapImporter
{
    private void Platform()
    {
        // Narrow maple boards, rounded apron, two lit access steps.
        float center = (Lip + Front) / 2;
        Round(Walnut, 0, .18f, center, 12.65f, .36f, Front - Lip, .91f, 14);
        Round(Gold, 0, .303f, center, 12.69f, .032f, Front - Lip + .04f, .93f, 14, .008f);
        Round(Ink, 0, .36f, center, 12.78f, .04f, Front - Lip + .12f, .97f, 14);
        Round(Maple, 0, .39f, center, 12.8f, .02f, Front - Lip + .14f, .98f, 14, .006f);
        for (int i = -60; i <= 60; i++)
            Box(Oak, i * .087f, .149f, Lip, .061f, .242f, .027f);
        for (int i = -31; i <= 31; i++)
        {
            float cut = Max(0, Abs(i) * .202f - 5.32f);
            float length = Front - Lip - 2 * (1 - Sqrt(1 - cut * cut));
            Box(i % 3 == 0 ? Finish(0xdca271, 1) : Maple, i * .202f, .4f, center, .199f, .006f, length);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Box(Oak, s * 4.43f, .097f, Lip - .26f, 1.62f, .194f, .53f);
            Box(Light, s * 4.43f, .15f, Lip - .53f, 1.47f, .016f, .018f);
            Box(Light, s * 2.7f, .24f, Lip - .009f, .28f, .028f, .02f);
        }
        // Low, stepped choir risers, leaving all Hall B positions on the flat deck.
        for (int row = 0; row < 2; row++)
        {
            float z = -1.76f + row * .89f;
            Box(Oak, 0, .5f + .11f * row, z, 10.3f, .2f + .22f * row, .9f);
            Box(Maple, 0, .6f + .22f * row, z, 10.36f, .042f, .94f);
            Box(Gold, 0, .535f + .22f * row, z - .452f, 10.2f, .008f, .01f);
        }
    }

    private void Organ()
    {
        Box(Rosewood, 0, 4.7f, Front + .1f, 16, 9.4f, .2f);
        for (int i = -49; i <= 49; i++)
        {
            float x = i * .16f;
            float wave = Cos(x * 2.7f);
            Box(i % 3 == 0 ? Oak : Walnut, x, 4.74f, .82f, .117f, 9.32f, .35f + wave * .27f);
        }
        Box(Walnut, 0, 1.36f, .1f, 9.48f, 1.15f, .76f);
        for (int i = -24; i <= 24; i++)
            Box(Oak, i * .19f, 1.38f, -.31f, .12f, .95f, .078f);
        Box(Gold, 0, 1.94f, -.04f, 9.53f, .052f, .83f);
        Box(Oak, 0, 2.02f, -.04f, 9.65f, .12f, .97f);
        for (int bank = -2; bank <= 2; bank++)
        {
            float x = bank * 1.82f;
            float peak = bank == 0 ? 7.68f : Abs(bank) == 1 ? 5.5f : 6.83f;
            Box(Rosewood, x, (peak + 2) * .5f, .302f, 1.82f, peak - 2, .1f);
            for (int i = -5; i <= 5; i++)
            {
                float height = peak - 2.3f - Abs(i) * .26f;
                float px = x + i * .144f;
                float z = -.24f + i * i * .011f;
                float width = .143f - .004f * Abs(i);
                Round(Pipe, px, 2.08f + height / 2, z, width, height, width, width / 2, 8, .003f);
                float mouth = 2.56f + Abs(i) * .047f;
                Box(Ink, px, mouth, z - width * .48f, .086f, .061f, .012f);
                Box(Gold, px, mouth - .05f, z - width * .48f, .088f, .03f, .016f);
                Round(Gold, px, 2.12f, z, width + .008f, .062f, width + .008f, width / 2 + .004f, 4, .003f);
                Round(Gold, px, 2.042f + height, z, width + .006f, .044f, width + .006f, width / 2 + .003f);
            }
            Box(Oak, x, peak, .01f, 1.84f, .14f, .82f);
            Box(Light, x, peak - .09f, -.27f, 1.68f, .027f, .04f);
        }
        for (int i = -3; i <= 2; i++)
        {
            float x = (i + .5f) * 1.82f;
            float h = Abs(x) < 1 ? 5.9f : 5.05f;
            Box(Oak, x, 2 + h / 2, -.055f, .18f, h, .87f);
            Box(Gold, x, 2 + h / 2, -.5f, .037f, h, .04f);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            frame = Pose(s * 6.5f, 0, -.62f, -s * 32);
            for (int i = -8; i <= 8; i++)
            {
                Box(i % 2 == 0 ? Oak : Maple, i * .182f, 4.59f, 0, .155f, 9.18f, .21f + .17f * Cos(i));
                if (i % 6 == 0) Box(Light, i * .182f, 4.45f, -.2f, .024f, 7.85f, .031f);
            }
        }
    }

    private static Matrix4x4 ChairFrame(int pair) =>
        Pose(2.43f + pair * 1.61f, StageHeight, -3.26f - pair * 1.01f, -139 + pair * 24);

    private static Matrix4x4 PianoFrame => Pose(PianoBase.x, PianoBase.y, PianoBase.z, PianoAngle);

    private void Ensemble()
    {
        for (int pair = 0; pair < 2; pair++)
        {
            // Aim the scores inward towards the centre of the platform.
            var seat = ChairFrame(pair);
            frame = seat;
            Round(Ink, 0, .46f, 0, .46f, .073f, .43f, .075f, 5, .017f);
            for (int side = -1; side <= 1; side += 2)
            {
                Round(Lacquer, .181f * side, .23f, .154f, .03f, .46f, .03f, .015f);
                Round(Lacquer, .181f * side, .4f, -.17f, .03f, .8f, .03f, .015f);
            }
            Round(Walnut, 0, .79f, -.177f, .455f, .16f, .051f, .025f);
            Round(Ink, 0, .021f, .63f, .355f, .042f, .355f, .1775f, 6);
            Round(Ink, 0, .5f, .63f, .024f, .96f, .024f, .012f);
            Round(Gold, 0, .67f, .63f, .036f, .07f, .036f, .018f);
            frame = seat * Pose(0, 1.024f, .63f, 0, 31);
            Box(Lacquer, 0, 0, 0, .546f, .34f, .017f);
            Box(Ink, 0, -.013f, .019f, .038f, .21f, .024f);
            Box(Gold, 0, .038f, .032f, .022f, .022f, .006f);
            Box(Ink, 0, -.17f, -.024f, .546f, .018f, .068f);
            for (int side = -1; side <= 1; side += 2)
            {
                Box(Ivory, side * .112f, 0, -.012f, .22f, .315f, .006f);
                for (int line = 0; line < 9; line++)
                    Box(Walnut, side * .112f, .108f - .027f * line, -.016f, .186f, .004f, .002f);
            }
        }
    }

    private void Piano()
    {
        var body = PianoFrame;
        frame = body;
        void Rim(float y, float h)
        {
            Round(Lacquer, 0, y, -.36f, 1.49f, h, 1.04f, .098f, 8, .009f);
            Round(Lacquer, -.23f, y, .41f, 1.03f, h, 1.58f, .48f, 16, .009f);
        }
        void Leg(float x, float z)
        {
            Round(Lacquer, x, .39f, z, .106f, .66f, .116f, .018f, 4, .009f);
            Round(Gold, x, .104f, z, .123f, .076f, .123f, .0615f, 6, .006f);
            frame = body * Pose(x, .046f, z, 0, 90);
            Round(Ink, 0, 0, 0, .092f, .052f, .092f, .046f, 6, .008f);
            Round(Gold, 0, 0, 0, .052f, .06f, .052f, .026f, 6);
            frame = body;
        }
        Leg(-.63f, -.75f);
        Leg(.63f, -.75f);
        Leg(-.25f, .98f);
        Rim(.825f, .3f);
        // Taper the strings towards the bridge and split the plate into three registers.
        Round(Gold, 0, .983f, -.31f, 1.34f, .016f, .814f, .068f, 5, .006f);
        Round(Gold, -.234f, .981f, .452f, .91f, .011f, 1.24f, .43f, 12);
        for (int i = 0; i < 3; i++)
        {
            float length = 1.61f - i * .47f;
            float x = -.435f + .439f * i;
            Round(Walnut, x, .996f, length / 2 - .67f, .371f, .014f, length, .153f, 5);
            for (int j = -12; j <= 12; j++)
            {
                float wire = length - .063f - Max(0, j) * .014f;
                Box(Pipe, x + j * .013f, 1.007f, wire / 2 - .639f, .0021f, .003f, wire);
            }
            Box(Gold, x, 1.012f, -.587f, .338f, .013f, .026f);
        }
        Box(Gold, 0, .864f, -.884f, .143f, .024f, .009f);
        Round(Lacquer, 0, .711f, -.96f, 1.49f, .084f, .268f, .034f, 4, .008f);
        Box(Velvet, 0, .787f, -.886f, 1.26f, .009f, .014f);
        for (int s = -1; s <= 1; s++)
            if (s != 0) Round(Lacquer, .683f * s, .788f, -.952f, .112f, .089f, .258f, .017f, 4, .008f);
        for (int i = 0; i < 52; i++)
        {
            float x = (i - 25.5f) * .024f;
            Round(Ivory, x, .769f, -.977f, .023f, .026f, .194f, .003f, 2, .001f);
            if (i % 7 != 1 && i % 7 != 4 && i < 51)
                Round(Lacquer, x + .012f, .794f, -.941f, .013f, .026f, .119f, .002f, 2, .0015f);
        }
        Box(Lacquer, 0, .493f, -.68f, .13f, .51f, .08f);
        for (int i = -1; i <= 1; i++)
            Box(Gold, i * .058f, .225f, -.75f, .044f, .04f, .18f);
        Round(Ink, 0, .48f, -1.41f, .81f, .105f, .359f, .068f, 5, .028f);
        for (int s = -1; s <= 1; s += 2)
            Box(Lacquer, .318f * s, .22f, -1.41f, .068f, .44f, .28f);
        frame = body * Pose(-.735f, .99f, 0, 0, 0, 28) * Pose(.735f, 0, 0);
        Rim(0, .044f);
        frame = body * Pose(.41f, 1.29f, -.59f, 0, 0, -12);
        Box(Gold, 0, 0, 0, .024f, .67f, .024f);
    }
}
