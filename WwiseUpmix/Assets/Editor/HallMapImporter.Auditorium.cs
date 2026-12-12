using UnityEngine;
using static UnityEngine.Mathf;
using static ConcertHall;

public sealed partial class HallMapImporter
{
    private void Chair()
    {
        Box(Ink, 0, .23f, 0, .19f, .46f, .32f);
        Round(Walnut, 0, .4f, 0, .51f, .07f, .49f, .066f, 2);
        Round(Velvet, 0, .47f, .015f, .49f, .102f, .47f, .078f, 2, .032f);
        var saved = frame;
        frame *= Pose(0, .66f, -.225f, 0, -9);
        frame *= Pose(0, 0, 0, 0, 90);
        Round(Walnut, 0, 0, 0, .51f, .065f, .53f, .085f);
        Round(Velvet, 0, .049f, 0, .49f, .095f, .52f, .09f, 2, .029f);
        Round(Carpet, 0, -.036f, 0, .432f, .014f, .435f, .068f, 2, .006f);
        Box(Gold, 0, -.045f, -.151f, .079f, .005f, .031f);
        frame = saved;
        Box(Ink, .284f, .365f, -.04f, .041f, .5f, .18f);
        Round(Oak, .284f, .636f, -.022f, .075f, .055f, .466f, .035f, 2);
    }

    private void SeatRow(bool distant)
    {
        for (int side = -1; side <= 1; side += 2)
        for (int j = 0; j < SeatsPerSide; j++)
        {
            frame = Pose(side * SeatX(j), 0, 0, side * SeatYaw(j));
            if (!distant)
            {
                Chair();
                continue;
            }
            Box(Ink, 0, .23f, 0, .19f, .46f, .32f);
            Box(Velvet, 0, .45f, 0, .49f, .136f, .47f);
            Box(Ink, .284f, .365f, -.04f, .041f, .5f, .18f);
            Box(Oak, .284f, .636f, -.022f, .075f, .055f, .466f);
            frame *= Pose(0, .66f, -.225f, 0, 81);
            Round(Walnut, 0, 0, 0, .51f, .065f, .53f, .085f, 1);
            Round(Velvet, 0, .049f, 0, .49f, .095f, .52f, .09f, 1);
            Round(Carpet, 0, -.036f, 0, .432f, .014f, .435f, .068f, 1);
            Box(Gold, 0, -.045f, -.151f, .079f, .005f, .031f);
        }
    }

    private void Stalls()
    {
        Box(Rosewood, 0, -.12f, -11, 16, .24f, 24);
        for (int i = 0; i < Rows; i++)
        {
            float z = FirstRow - Pitch * i;
            float y = Rise * i;
            float depth = i == Rows - 1 ? z - Back + Pitch / 2 : Pitch;
            float center = z + (Pitch - depth) / 2;
            Box(Carpet, 0, y - .08f, center, 15.94f, .17f, depth);
            for (int side = -1; side <= 1; side += 2)
            {
                Box(Rosewood, side * 3.38f, y + .01f, z, 4.96f, .018f, Pitch);
                foreach (float x in new[] { .81f, 5.96f })
                {
                    Box(Gold, side * x, y + .01f, center, .027f, .02f, depth);
                    Box(Light, side * x, y + .024f, z + .43f, .05f, .012f, .12f);
                }
            }
        }
    }

    private void Gallery()
    {
        // Continuous horseshoe, with a timber fascia and brass balustrade.
        void Balcony(float length, float depth, int chairs)
        {
            var saved = frame;
            Box(Walnut, 0, 4.02f, -depth / 2, length, .32f, depth);
            Box(Carpet, 0, 4.19f, -depth / 2, length, .04f, depth);
            Box(Oak, 0, 4.28f, 0, length, .8f, .13f);
            Box(Gold, 0, 4.7f, 0, length, .055f, .17f);
            Box(Gold, 0, 5.11f, 0, length, .05f, .074f);
            Box(Light, 0, 3.92f, .067f, length, .023f, .018f);
            Box(Rosewood, 0, 4.04f, .067f, length, .078f, .035f);
            Box(Gold, 0, 4.09f, .079f, length, .012f, .021f);
            for (int j = 0; j < chairs * 5; j++)
                Box(Oak, length * ((j + .5f) / (chairs * 5) - .5f), 4.366f, .067f,
                    length / (chairs * 5) - .013f, .49f, .036f);
            for (int i = 0; i < chairs; i++)
            {
                float x = length * ((i + .5f) / chairs - .5f);
                Box(Gold, x, 4.91f, 0, .023f, .41f, .023f);
                Box(Walnut, x, 4.3f, .066f, .025f, .68f, .025f);
                frame = saved * Pose(x, 4.21f, -.74f);
                Chair();
                frame = saved;
            }
        }
        frame = Pose(0, 0, -19.8f);
        Balcony(12.4f, 3.2f, GallerySeats);
        for (int s = -1; s <= 1; s += 2)
        {
            frame = Pose(s * 6.2f, 0, -14.5f, -90 * s);
            Balcony(17, 1.8f, 26);
            Box(Oak, s * 8.45f, 4.28f, -.9f, .1f, .81f, 1.8f);
        }
    }

    private void Door()
    {
        Box(Ink, 0, 1.22f, .11f, 2.07f, 2.44f, .19f);
        for (int s = -1; s <= 1; s += 2)
        {
            Box(Walnut, s * .466f, 1.15f, .212f, .913f, 2.3f, .04f);
            Box(Rosewood, s * .466f, 1.15f, .237f, .748f, 2.11f, .018f);
            Box(Walnut, s * .466f, 1.15f, .248f, .704f, 2.065f, .016f);
            Box(Gold, s * .466f, .168f, .258f, .704f, .098f, .008f);
            Box(Gold, s * .103f, 1.09f, .27f, .03f, .54f, .08f);
            Box(Gold, s * .97f, 1.19f, .216f, .034f, 2.38f, .034f);
        }
        Box(Light, 0, 2.56f, .16f, .46f, .12f, .04f);
    }

    private void Walls()
    {
        for (int side = -1; side <= 1; side += 2)
        {
            frame = Pose(side * HalfWidth, 0, -11, -90 * side);
            Box(Rosewood, 0, 4.7f, -.09f, 24, 9.4f, .18f);
            var saved = frame;
            for (int i = 0; i < 8; i++)
            {
                frame = saved * Pose(3 * i - 10.5f, 0, 0);
                Box(Walnut, 0, 1.87f, .02f, 2.93f, 3.74f, .06f);
                Box(Oak, 0, 6.56f, .02f, 2.93f, 5.48f, .06f);
                for (int j = -6; j <= 6; j++)
                {
                    Box(j % 2 == 0 ? Maple : Oak, j * .196f, 6.49f, .115f,
                        .108f, 5.21f, .16f + .09f * Cos(j * 1.8f));
                }
                Box(Oak, 1.44f, 4.63f, .095f, .22f, 9.26f, .31f);
                Box(Gold, 1.44f, 4.63f, .26f, .037f, 9.26f, .035f);
                bool door = i == 4 && side == 1 || i == 3 && side == -1 || i == 1 && side == 1 || i == 6 && side == -1;
                if (!door)
                {
                    Box(Rosewood, 0, 1.02f, .064f, 2.786f, 1.94f, .047f);
                    for (int j = -8; j <= 8; j++)
                        Box(Walnut, j * .16f, 1.02f, .09f, .146f, 1.91f, .032f);
                    Box(Gold, 0, 2.03f, .065f, 2.77f, .016f, .054f);
                    Box(Gold, 0, 2.94f, .14f, .235f, 1.14f, .105f);
                    Round(Light, 0, 2.97f, .222f, .112f, .83f, .112f, .056f);
                    for (int j = -1; j <= 1; j++)
                        Lamp(0, 2.97f + j * .29f, .298f, .89f, .31f);
                    for (int s = -1; s <= 1; s += 2)
                        Round(Gold, 0, 2.97f + s * .42f, .222f, .128f, .042f, .128f, .064f);
                }
            }
            frame = saved * Pose(1.5f * side, 0, .01f);
            Door();
            frame = saved * Pose(-7.5f * side, .92f, .01f);
            Door();
        }
        frame = Pose(0, 0, Back);
        Box(Walnut, 0, 4.7f, -.1f, 16, 9.4f, .2f);
        for (int i = -38; i <= 38; i++)
            Box(Oak, i * .2f, 7.31f, 0, .11f, 4.1f, .22f);
        frame *= Pose(0, (Rows - 1) * Rise, 0);
        Door();
    }

    private void Ceiling()
    {
        Box(Rosewood, 0, 9.47f, -11, 16, .2f, 24);
        for (int i = 0; i < 8; i++)
        {
            float z = -3 * i - .5f;
            Box(Walnut, 0, 9.05f, z, 16, .65f, .28f);
            for (int j = -2; j <= 2; j++)
            {
                float y = 8.33f - .28f * j * j;
                for (int s = -1; s <= 1; s += 2)
                    Box(Ink, 2.91f * j, (9 + y) / 2, z + s * .8f, .026f, 9 - y, .026f);
                frame = Pose(2.91f * j, y, z, 0, 0, -10 * j);
                Round(Maple, 0, 0, 0, 2.86f, .12f, 2.78f, .24f, 5, .036f);
                Box(Light, 0, -.07f, -1.25f, 2.38f, .025f, .069f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Round(Ink, .83f * s, -.07f, 0, .27f, .044f, .27f, .135f);
                    Round(Light, .83f * s, -.097f, 0, .195f, .018f, .195f, .0975f);
                    Lamp(.83f * s, -.123f, 0, .91f, .52f);
                }
                frame = Matrix4x4.identity;
            }
        }
    }
}
