using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using KittyKart.Core;

namespace KittyKart.Windows;

public enum Mood { Awake, Happy, Asleep }

/// <summary>Draws the kitties with plain shapes, so the plugin needs no image files.</summary>
public static class CatPainter
{
    private readonly record struct Fur(uint Main, uint Dark, uint Light, uint Ear, uint Line, uint Eye);

    private static uint Rgb(uint rgb, float alpha = 1f) => ImGui.GetColorU32(Theme.Hex(rgb, alpha));

    private static Fur FurOf(Coat coat) => coat switch
    {
        Coat.OrangeTabby => new(Rgb(0xF6B26B), Rgb(0xDE8A3E), Rgb(0xFFF1DF), Rgb(0xF8C4B4), Rgb(0x5C3A21), Rgb(0x3E2A1A)),
        Coat.Tuxedo => new(Rgb(0x4A4752), Rgb(0x35323C), Rgb(0xFFFFFF), Rgb(0xE9A9B5), Rgb(0x2A2730), Rgb(0xF3D36B)),
        Coat.Calico => new(Rgb(0xFFF8EF), Rgb(0x5A4A48), Rgb(0xF2A65E), Rgb(0xF8C4B4), Rgb(0x5C4038), Rgb(0x4B6B45)),
        Coat.Siamese => new(Rgb(0xF5E8D3), Rgb(0x7A5C4B), Rgb(0xF5E8D3), Rgb(0x9A7864), Rgb(0x3F2C23), Rgb(0x69B4E8)),
        Coat.Grey => new(Rgb(0xA9B2C0), Rgb(0x848EA0), Rgb(0xDDE2EA), Rgb(0xEFB9C2), Rgb(0x3F4654), Rgb(0x34402F)),
        Coat.Snow => new(Rgb(0xFFFFFF), Rgb(0xE8E4EC), Rgb(0xFFFFFF), Rgb(0xF9C5CE), Rgb(0x6B5F70), Rgb(0x4A90C8)),
        Coat.Void => new(Rgb(0x322D3D), Rgb(0x211D2A), Rgb(0x322D3D), Rgb(0x6D5A7D), Rgb(0x15121B), Rgb(0xF6E05E)),
        Coat.Bunny => new(Rgb(0xFFF6EE), Rgb(0xE9D5C6), Rgb(0xFFFFFF), Rgb(0xF9BFCB), Rgb(0x6E5148), Rgb(0x5A3440)),
        Coat.Lizard => new(Rgb(0x8FD3A6), Rgb(0x5FAE82), Rgb(0xEAF7D8), Rgb(0xF3E6C8), Rgb(0x2F5A48), Rgb(0xFFCB52)),
        Coat.Chocolate => new(Rgb(0x9A6B4F), Rgb(0x74492F), Rgb(0xEBD3BD), Rgb(0xE8AFA5), Rgb(0x3E2518), Rgb(0x2B1810)),
        Coat.Lilac => new(Rgb(0xCDBDE6), Rgb(0xA995CC), Rgb(0xF5EFFC), Rgb(0xF6C3D6), Rgb(0x594A75), Rgb(0x4A3A6B)),
        Coat.Strawberry => new(Rgb(0xFBC0CC), Rgb(0xEE95A8), Rgb(0xFFF3F1), Rgb(0xFF9DB5), Rgb(0x7A3F50), Rgb(0x6B2F42)),
        Coat.Matcha => new(Rgb(0xA5CF7E), Rgb(0x78A653), Rgb(0xF1F8E2), Rgb(0xF7C3C0), Rgb(0x3F5A2B), Rgb(0x2F4420)),
        Coat.CocoaBunny => new(Rgb(0xB98A6C), Rgb(0x96694D), Rgb(0xF6E6D6), Rgb(0xF3BDB4), Rgb(0x4F3122), Rgb(0x2F1C12)),
        Coat.GreyBunny => new(Rgb(0xB9BFCB), Rgb(0x949CAC), Rgb(0xEEF0F4), Rgb(0xF4BFCA), Rgb(0x474D5C), Rgb(0x2F3442)),
        Coat.PinkBunny => new(Rgb(0xFCD0DA), Rgb(0xF2AABB), Rgb(0xFFFFFF), Rgb(0xFF9DB5), Rgb(0x7E4657), Rgb(0x6B2F42)),
        Coat.NightBunny => new(Rgb(0x47425A), Rgb(0x35314A), Rgb(0xFFFFFF), Rgb(0xB58AB8), Rgb(0x242033), Rgb(0xF2A7C3)),
        Coat.BlueLizard => new(Rgb(0x8CC4EE), Rgb(0x5C9AD0), Rgb(0xE6F4FD), Rgb(0xF5EBD3), Rgb(0x294C6E), Rgb(0xFFD35C)),
        Coat.PurpleLizard => new(Rgb(0xB8A0E4), Rgb(0x8E72C4), Rgb(0xF0E8FB), Rgb(0xF6E7C6), Rgb(0x46326E), Rgb(0xFFD35C)),
        Coat.PinkLizard => new(Rgb(0xF7A9BC), Rgb(0xDF7F99), Rgb(0xFFEDEA), Rgb(0xFFF1D6), Rgb(0x74374A), Rgb(0x8FE0C4)),
        Coat.NightLizard => new(Rgb(0x4B4A63), Rgb(0x34334A), Rgb(0x8B88A8), Rgb(0xD8C7E8), Rgb(0x201F30), Rgb(0xFF8C78)),
        Coat.GalaxyKitty or Coat.GalaxyBunny or Coat.GalaxyLizard => new(Rgb(0x6A4FC0), Rgb(0x4B3594), Rgb(0xF1EAFF), Rgb(0xF6C8F0), Rgb(0x2A1C5A), Rgb(0x9BF3FF)),
        _ => new(Rgb(0xFBE3BF), Rgb(0xEFCB98), Rgb(0xFFF7EA), Rgb(0xF8C4B4), Rgb(0x6B4B34), Rgb(0x4A3423)),
    };

    /// <param name="lookAt">Screen position the eyes follow, usually the mouse.</param>
    public static void Head(ImDrawListPtr dl, Vector2 center, float size, Coat coat, Mood mood, double time, int seed = 0, bool partyHat = false, Vector2? lookAt = null, Accessory accessory = Accessory.None)
    {
        var u = size / 2;
        var bob = mood == Mood.Asleep ? (float)Math.Sin((time * 1.4) + seed) * 0.025f : 0f;
        var fur = FurOf(coat);
        var bunny = Array.IndexOf(Labels.Bunnies, coat) >= 0;
        var lizard = Array.IndexOf(Labels.Lizards, coat) >= 0;
        var galaxy = IsGalaxy(coat);
        Vector2 P(float x, float y) => center + (new Vector2(x, y + bob) * u);
        uint Sky(Vector2 at) => GalaxyColour((at - center) / u, time);
        var line = Math.Max(1f, size * 0.022f);

        // Collars and scarves go behind the head, so only the part under the chin shows.
        if (accessory == Accessory.BellCollar)
        {
            Ellipse(dl, P(0, 0.58f), new Vector2(0.56f, 0.40f) * u, Rgb(0xE8566F), fur.Line, line);
        }
        else if (accessory == Accessory.Scarf)
        {
            Quad(dl, P(0.20f, 0.80f), P(0.46f, 0.74f), P(0.58f, 1.14f), P(0.30f, 1.20f), Rgb(0x4FA3A5), fur.Line, line);
            dl.AddLine(P(0.29f, 1.06f), P(0.55f, 1.01f), Rgb(0xFFF1DF), size * 0.035f);
            Ellipse(dl, P(0, 0.62f), new Vector2(0.70f, 0.42f) * u, Rgb(0x5FBDBF), fur.Line, line);
        }

        // Ears first, so the head overlaps their base. One twitches every few seconds.
        var twitch = ((time + (seed % 7)) % 5.0) < 0.18 ? 0.07f : 0f;
        foreach (var side in stackalloc float[] { -1f, 1f })
        {
            if (bunny)
            {
                var lean = side * (0.20f + (side > 0 ? twitch * 2 : 0f));
                Ellipse(dl, P(side * 0.44f, -0.74f), new Vector2(0.21f, 0.56f) * u, fur.Main, fur.Line, line, lean);
                if (galaxy) GalaxyEllipse(dl, P(side * 0.44f, -0.74f), new Vector2(0.21f, 0.56f) * u, Sky, fur.Line, line, lean);
                Ellipse(dl, P(side * 0.45f, -0.74f), new Vector2(0.10f, 0.40f) * u, fur.Ear, angle: lean);
                continue;
            }

            if (lizard)
            {
                Triangle(dl, P(side * 0.70f, 0.20f), P(side * 1.10f, -0.14f), P(side * 0.74f, -0.16f), fur.Ear, fur.Line, line);
                Triangle(dl, P(side * 0.76f, -0.10f), P(side * 0.98f, -0.82f), P(side * 0.36f, -0.44f), fur.Ear, fur.Line, line);
                dl.AddLine(P(side * 0.84f, -0.36f), P(side * 0.62f, -0.50f), fur.Line, line * 0.8f);
                dl.AddLine(P(side * 0.90f, -0.56f), P(side * 0.76f, -0.65f), fur.Line, line * 0.8f);
                continue;
            }

            var tip = P(side * (0.66f + (side > 0 ? twitch : 0f)), -0.84f);
            var earColour = coat == Coat.Siamese || (coat == Coat.Calico && side > 0) ? fur.Dark : coat == Coat.Calico ? fur.Light : fur.Main;
            Vector2 outer = P(side * 0.80f, 0.02f), inner = P(side * 0.10f, -0.50f);
            Triangle(dl, outer, tip, inner, earColour, fur.Line, line);
            if (galaxy)
            {
                dl.PrimReserve(3, 3);
                GalaxyTriangle(dl, outer, tip, inner, Sky);
                dl.AddLine(outer, tip, fur.Line, line);
                dl.AddLine(tip, inner, fur.Line, line);
            }

            Fill(dl, P(side * 0.67f, -0.20f), Vector2.Lerp(tip, P(side * 0.5f, -0.4f), 0.28f), P(side * 0.32f, -0.42f), fur.Ear);
        }

        Ellipse(dl, P(0, 0.12f), new Vector2(0.86f, 0.70f) * u, fur.Main, fur.Line, line);
        if (galaxy)
        {
            GalaxyEllipse(dl, P(0, 0.12f), new Vector2(0.86f, 0.70f) * u, Sky, fur.Line, line);
            Stars(dl, P, u, time, seed);
        }

        var tabby = coat is Coat.OrangeTabby or Coat.Grey or Coat.Cream or Coat.Chocolate or Coat.Lilac or Coat.Strawberry or Coat.Matcha;
        switch (coat)
        {
            case var _ when tabby:
                foreach (var x in stackalloc float[] { -0.2f, 0f, 0.2f })
                    dl.AddLine(P(x, -0.50f + Math.Abs(x * 0.2f)), P(x * 0.75f, -0.25f), fur.Dark, size * 0.05f);
                foreach (var side in stackalloc float[] { -1f, 1f })
                {
                    dl.AddLine(P(side * 0.79f, 0.12f), P(side * 0.62f, 0.14f), fur.Dark, size * 0.04f);
                    dl.AddLine(P(side * 0.76f, 0.32f), P(side * 0.60f, 0.30f), fur.Dark, size * 0.04f);
                }

                break;
            case Coat.Calico:
                Ellipse(dl, P(-0.42f, -0.12f), new Vector2(0.30f, 0.27f) * u, fur.Light);
                Ellipse(dl, P(0.44f, -0.10f), new Vector2(0.28f, 0.27f) * u, fur.Dark);
                break;
            case var _ when lizard:
                Ellipse(dl, P(0, 0.46f), new Vector2(0.56f, 0.30f) * u, fur.Light);
                if (galaxy) break; // Stars instead of spots.
                foreach (var (x, y) in stackalloc (float, float)[] { (0f, -0.38f), (-0.17f, -0.26f), (0.17f, -0.26f), (0f, -0.15f) })
                    Ellipse(dl, P(x, y), new Vector2(0.075f, 0.06f) * u, fur.Dark);
                break;
            case Coat.Siamese:
                Ellipse(dl, P(0, 0.30f), new Vector2(0.42f, 0.40f) * u, fur.Dark);
                break;
        }

        if (tabby || coat == Coat.Tuxedo)
        {
            Ellipse(dl, P(-0.15f, 0.42f), new Vector2(0.24f, 0.20f) * u, fur.Light);
            Ellipse(dl, P(0.15f, 0.42f), new Vector2(0.24f, 0.20f) * u, fur.Light);
        }

        if (coat == Coat.Tuxedo)
            Fill(dl, P(0, -0.32f), P(-0.13f, 0.34f), P(0.13f, 0.34f), fur.Light);

        // Dark coats need a light line for the face to stay readable.
        var faceLine = galaxy || coat is Coat.Void or Coat.Siamese or Coat.NightBunny ? Rgb(0xE9DDF2) : fur.Line;
        var whisker = galaxy || coat is Coat.Void or Coat.Tuxedo or Coat.NightBunny ? Rgb(0xE9DDF2, 0.75f) : (fur.Line & 0x00FFFFFF) | 0x8C000000;

        Ellipse(dl, P(-0.55f, 0.36f), new Vector2(0.13f, 0.08f) * u, Rgb(0xFF8FA3, 0.50f));
        Ellipse(dl, P(0.55f, 0.36f), new Vector2(0.13f, 0.08f) * u, Rgb(0xFF8FA3, 0.50f));

        Eyes(dl, P, u, line, fur, coat, mood, time, seed, center, lookAt);

        if (lizard)
        {
            LizardMouth(dl, P, u, line, fur, mood);
        }
        else
        {
            if (bunny)
            {
                // Two little front teeth.
                Quad(dl, P(-0.085f, 0.44f), P(0, 0.44f), P(0, 0.59f), P(-0.075f, 0.59f), fur.Light, fur.Line, line * 0.7f);
                Quad(dl, P(0, 0.44f), P(0.085f, 0.44f), P(0.075f, 0.59f), P(0, 0.59f), fur.Light, fur.Line, line * 0.7f);
            }

            Fill(dl, P(-0.075f, 0.27f), P(0.075f, 0.27f), P(0, 0.35f), Rgb(0xF2798F));
            Curve(dl, P(0, 0.35f), P(-0.02f, 0.49f), P(-0.17f, 0.50f), P(-0.20f, 0.41f), faceLine, line);
            Curve(dl, P(0, 0.35f), P(0.02f, 0.49f), P(0.17f, 0.50f), P(0.20f, 0.41f), faceLine, line);

            foreach (var side in stackalloc float[] { -1f, 1f })
            {
                dl.AddLine(P(side * 0.66f, 0.26f), P(side * 1.02f, 0.18f), whisker, line * 0.8f);
                dl.AddLine(P(side * 0.66f, 0.38f), P(side * 1.02f, 0.42f), whisker, line * 0.8f);
            }
        }

        if (accessory == Accessory.BellCollar)
        {
            Ellipse(dl, P(0, 0.96f), new Vector2(0.13f, 0.13f) * u, Rgb(0xFFD25E), fur.Line, line);
            dl.AddLine(P(-0.08f, 0.95f), P(0.08f, 0.95f), fur.Line, line * 0.8f);
            dl.AddLine(P(0, 0.97f), P(0, 1.06f), fur.Line, line * 0.8f);
        }

        // The birthday hat takes the place of anything else on the head.
        if (partyHat)
        {
            Triangle(dl, P(-0.27f, -0.44f), P(0.06f, -1.12f), P(0.29f, -0.44f), Rgb(0x8EC5FF), fur.Line, line);
            dl.AddLine(P(-0.13f, -0.66f), P(0.21f, -0.62f), Rgb(0xFFE27A), size * 0.045f);
            dl.AddCircleFilled(P(0.06f, -1.10f), 0.10f * u, Rgb(0xFF8FA3));
        }
        else
        {
            Headwear(dl, P, u, line, fur, accessory);
        }

        if (mood == Mood.Asleep)
        {
            for (var i = 0; i < 2; i++)
            {
                var phase = (float)(((time * 0.35) + (seed * 0.13) + (i * 0.5)) % 1.0);
                var at = P(0.62f + (phase * 0.24f), -0.62f - (phase * 0.34f));
                Zed(dl, at, (0.08f + (phase * 0.07f)) * u, ImGui.GetColorU32(ImGuiCol.TextDisabled, 1f - phase), line);
            }
        }
    }

    private static bool IsGalaxy(Coat coat) => coat is Coat.GalaxyKitty or Coat.GalaxyBunny or Coat.GalaxyLizard;

    private static readonly Vector4[] GalaxyColours = [Theme.Hex(0xFF6FB5), Theme.Hex(0xFFB27A), Theme.Hex(0xFFE08A), Theme.Hex(0x62E0C8), Theme.Hex(0x4FA8FF), Theme.Hex(0x6A5CF0), Theme.Hex(0xB45CF0)];

    /// <summary>A rainbow that slowly drifts, with darker clouds of deep space. The position is measured from the middle of the head.</summary>
    private static uint GalaxyColour(Vector2 at, double time)
    {
        var turn = ((at.X * 0.30) + (at.Y * 0.42) + (time * 0.04)) % 1.0;
        var place = (float)((turn + 1.0) % 1.0) * GalaxyColours.Length;
        var first = (int)place % GalaxyColours.Length;
        var rainbow = Vector4.Lerp(GalaxyColours[first], GalaxyColours[(first + 1) % GalaxyColours.Length], place - (int)place);
        var cloud = 0.22f + (0.20f * MathF.Sin((at.X * 4.2f) - (at.Y * 3.1f) + (float)(time * 0.5)));
        return ImGui.GetColorU32(Vector4.Lerp(rainbow, Theme.Hex(0x3A2488), cloud));
    }

    /// <summary>ImGui shapes only take one colour, so this builds the oval from little triangles with a colour on every corner.</summary>
    private static void GalaxyEllipse(ImDrawListPtr dl, Vector2 center, Vector2 radius, Func<Vector2, uint> colour, uint outline, float line, float angle = 0)
    {
        const int steps = 32, rings = 4;
        var (tiltSin, tiltCos) = MathF.SinCos(angle);
        Vector2 At(int ring, int step)
        {
            var (sin, cos) = MathF.SinCos(step % steps * MathF.Tau / steps);
            var (x, y) = (cos * radius.X * ring / rings, sin * radius.Y * ring / rings);
            return center + new Vector2((x * tiltCos) - (y * tiltSin), (x * tiltSin) + (y * tiltCos));
        }

        const int corners = steps * ((rings * 2) - 1) * 3;
        dl.PrimReserve(corners, corners);
        for (var i = 0; i < steps; i++)
        {
            GalaxyTriangle(dl, center, At(1, i), At(1, i + 1), colour);
            for (var ring = 1; ring < rings; ring++)
            {
                GalaxyTriangle(dl, At(ring, i), At(ring + 1, i), At(ring + 1, i + 1), colour);
                GalaxyTriangle(dl, At(ring, i), At(ring + 1, i + 1), At(ring, i + 1), colour);
            }
        }

        Span<Vector2> edge = stackalloc Vector2[steps];
        for (var i = 0; i < steps; i++) edge[i] = At(rings, i);
        dl.AddPolyline(ref edge[0], steps, outline, ImDrawFlags.Closed, line);
    }

    private static void GalaxyTriangle(ImDrawListPtr dl, Vector2 a, Vector2 b, Vector2 c, Func<Vector2, uint> colour)
    {
        var white = ImGui.GetFontTexUvWhitePixel();
        dl.PrimVtx(a, white, colour(a));
        dl.PrimVtx(b, white, colour(b));
        dl.PrimVtx(c, white, colour(c));
    }

    private static void Stars(ImDrawListPtr dl, Func<float, float, Vector2> p, float u, double time, int seed)
    {
        var i = 0;
        foreach (var (x, y, size) in stackalloc (float, float, float)[] { (-0.30f, -0.34f, 0.13f), (0.22f, -0.42f, 0.09f), (0.02f, -0.16f, 0.07f), (0.62f, -0.10f, 0.09f), (-0.68f, 0.02f, 0.07f), (-0.58f, 0.56f, 0.08f), (0.52f, 0.60f, 0.10f) })
        {
            var shine = 0.65f + (0.35f * (float)Math.Sin((time * 2.2) + seed + (i++ * 1.9)));
            Vector2 at = p(x, y), tall = new(0, size * shine * u), wide = new(size * shine * u * 0.8f, 0);
            var colour = Rgb(0xFFFFFF, 0.55f + (0.45f * shine));
            Fill(dl, at - tall, at + (wide * 0.25f), at - (wide * 0.25f), colour);
            Fill(dl, at + tall, at + (wide * 0.25f), at - (wide * 0.25f), colour);
            Fill(dl, at - wide, at + (tall * 0.25f), at - (tall * 0.25f), colour);
            Fill(dl, at + wide, at + (tall * 0.25f), at - (tall * 0.25f), colour);
        }
    }

    /// <summary>Two nostrils and a wide smile, with the tongue out when happy.</summary>
    private static void LizardMouth(ImDrawListPtr dl, Func<float, float, Vector2> p, float u, float line, Fur fur, Mood mood)
    {
        if (mood == Mood.Happy)
        {
            var pink = Rgb(0xF2798F);
            dl.AddLine(p(0.10f, 0.50f), p(0.13f, 0.68f), pink, u * 0.08f);
            dl.AddLine(p(0.13f, 0.67f), p(0.06f, 0.78f), pink, u * 0.05f);
            dl.AddLine(p(0.13f, 0.67f), p(0.22f, 0.77f), pink, u * 0.05f);
        }

        foreach (var side in stackalloc float[] { -1f, 1f })
            dl.AddCircleFilled(p(side * 0.08f, 0.30f), u * 0.03f, fur.Line);
        Curve(dl, p(-0.34f, 0.40f), p(-0.16f, 0.55f), p(0.16f, 0.55f), p(0.34f, 0.40f), fur.Line, line * 1.2f);
    }

    private static void Headwear(ImDrawListPtr dl, Func<float, float, Vector2> p, float u, float line, Fur fur, Accessory accessory)
    {
        switch (accessory)
        {
            case Accessory.Bow:
                foreach (var side in stackalloc float[] { -1f, 1f })
                {
                    Vector2 inner = p(0.46f, -0.50f), top = p(0.46f + (side * 0.29f), -0.70f), bottom = p(0.46f + (side * 0.29f), -0.32f);
                    Triangle(dl, inner, top, bottom, Rgb(0xFF7F9C), fur.Line, line);
                    dl.AddLine(bottom, inner, fur.Line, line);
                }

                Ellipse(dl, p(0.46f, -0.51f), new Vector2(0.09f, 0.11f) * u, Rgb(0xE8567A), fur.Line, line);
                break;

            case Accessory.FlowerCrown:
                Curve(dl, p(-0.60f, -0.36f), p(-0.34f, -0.62f), p(0.34f, -0.62f), p(0.60f, -0.36f), Rgb(0x7DB46C), u * 0.09f);
                Flower(dl, p(-0.56f, -0.38f), u * 0.13f, Rgb(0xC9A7F5));
                Flower(dl, p(-0.30f, -0.52f), u * 0.14f, Rgb(0x8EC5FF));
                Flower(dl, p(0, -0.57f), u * 0.16f, Rgb(0xFF9DB5));
                Flower(dl, p(0.30f, -0.52f), u * 0.14f, Rgb(0x8EC5FF));
                Flower(dl, p(0.56f, -0.38f), u * 0.13f, Rgb(0xC9A7F5));
                break;

            case Accessory.TinyCrown:
                var gold = Rgb(0xFFD25E);
                foreach (var x in stackalloc float[] { -0.17f, 0.17f, 0f })
                    Triangle(dl, p(x - 0.11f, -0.62f), p(x * 1.25f, x == 0f ? -0.98f : -0.88f), p(x + 0.11f, -0.62f), gold, fur.Line, line);
                Quad(dl, p(-0.28f, -0.66f), p(0.28f, -0.66f), p(0.26f, -0.48f), p(-0.26f, -0.48f), gold, fur.Line, line);
                dl.AddCircleFilled(p(-0.15f, -0.57f), u * 0.04f, Rgb(0x6FC3F7));
                dl.AddCircleFilled(p(0, -0.57f), u * 0.05f, Rgb(0xF2607D));
                dl.AddCircleFilled(p(0.15f, -0.57f), u * 0.04f, Rgb(0x6FC3F7));
                break;
        }
    }

    private static void Flower(ImDrawListPtr dl, Vector2 center, float radius, uint petals)
    {
        for (var i = 0; i < 5; i++)
        {
            var (sin, cos) = MathF.SinCos((i * MathF.Tau / 5) - (MathF.PI / 2));
            dl.AddCircleFilled(center + (new Vector2(cos, sin) * radius * 0.58f), radius * 0.50f, petals);
        }

        dl.AddCircleFilled(center, radius * 0.36f, Rgb(0xFFD25E));
    }

    private static void Eyes(ImDrawListPtr dl, Func<float, float, Vector2> p, float u, float line, Fur fur, Coat coat, Mood mood, double time, int seed, Vector2 center, Vector2? lookAt)
    {
        var closed = IsGalaxy(coat) || coat is Coat.Void or Coat.Tuxedo or Coat.Calico or Coat.NightBunny or Coat.NightLizard ? Rgb(coat == Coat.Calico ? 0x3B2C28u : 0xF1E6F8u) : fur.Line;
        var blink = mood == Mood.Awake && ((time + (seed * 0.7)) % 4.2) < 0.13;
        var look = Vector2.Zero;
        if (lookAt is { } target)
        {
            var d = target - center;
            var length = d.Length();
            if (length > 1) look = d / length * Math.Min(1f, length / (u * 2)) * 0.045f * u;
        }

        foreach (var side in stackalloc float[] { -1f, 1f })
        {
            const float x = 0.37f;
            if (mood == Mood.Asleep || blink)
                Curve(dl, p((side * x) - 0.13f, 0.08f), p((side * x) - 0.06f, 0.17f), p((side * x) + 0.06f, 0.17f), p((side * x) + 0.13f, 0.08f), closed, line * 1.3f);
            else if (mood == Mood.Happy)
                Curve(dl, p((side * x) - 0.14f, 0.13f), p((side * x) - 0.07f, -0.04f), p((side * x) + 0.07f, -0.04f), p((side * x) + 0.14f, 0.13f), closed, line * 1.5f);
            else if (IsGalaxy(coat) || coat is Coat.Tuxedo or Coat.Void or Coat.Siamese or Coat.NightBunny || Array.IndexOf(Labels.Lizards, coat) >= 0)
            {
                // Bright iris with a pupil.
                Ellipse(dl, p(side * x, 0.08f), new Vector2(0.15f, 0.17f) * u, fur.Eye);
                Ellipse(dl, p(side * x, 0.08f) + look, new Vector2(0.07f, 0.13f) * u, Rgb(0x1B1720));
                dl.AddCircleFilled(p((side * x) - 0.04f, 0.02f) + look, 0.035f * u, Rgb(0xFFFFFF));
            }
            else
            {
                if (coat == Coat.Calico) Ellipse(dl, p(side * x, 0.08f), new Vector2(0.15f, 0.18f) * u, Rgb(0xFFFFFF));
                Ellipse(dl, p(side * x, 0.08f) + look, new Vector2(0.115f, 0.15f) * u, fur.Eye);
                dl.AddCircleFilled(p((side * x) - 0.04f, 0.02f) + look, 0.045f * u, Rgb(0xFFFFFF));
            }
        }
    }

    /// <summary>A little cat trotting to the right, used while travelling.</summary>
    public static void Trotting(ImDrawListPtr dl, Vector2 feet, float size, Coat coat, double time)
    {
        var fur = FurOf(coat);
        var step = (float)Math.Sin(time * 11);
        var hop = Math.Abs(step) * size * 0.05f;
        Vector2 P(float x, float y) => feet + new Vector2(x * size, (y * size) - hop);

        foreach (var (x, dir) in stackalloc (float, float)[] { (-0.38f, 1f), (-0.24f, -1f), (0.10f, -1f), (0.24f, 1f) })
            dl.AddLine(P(x, -0.30f), feet + (new Vector2(x + (dir * step * 0.11f), -0.02f) * size), fur.Dark, size * 0.12f);
        var sway = (float)Math.Sin(time * 5) * 0.08f;
        Curve(dl, P(-0.45f, -0.45f), P(-0.72f, -0.42f), P(-0.62f, -0.80f), P(-0.80f + sway, -0.92f), fur.Main, size * 0.11f);
        Ellipse(dl, P(-0.08f, -0.42f), new Vector2(0.46f, 0.23f) * size, fur.Main);
        Head(dl, P(0.42f, -0.66f), size * 0.62f, coat, Mood.Happy, time);
    }

    public static void Paw(ImDrawListPtr dl, Vector2 center, float size, uint colour)
    {
        var u = size / 2;
        Ellipse(dl, center + (new Vector2(0, 0.32f) * u), new Vector2(0.52f, 0.42f) * u, colour);
        dl.AddCircleFilled(center + (new Vector2(-0.68f, -0.10f) * u), 0.21f * u, colour);
        dl.AddCircleFilled(center + (new Vector2(-0.25f, -0.52f) * u), 0.23f * u, colour);
        dl.AddCircleFilled(center + (new Vector2(0.25f, -0.52f) * u), 0.23f * u, colour);
        dl.AddCircleFilled(center + (new Vector2(0.68f, -0.10f) * u), 0.21f * u, colour);
    }

    public static void Heart(ImDrawListPtr dl, Vector2 center, float size, uint colour)
    {
        var r = size * 0.27f;
        dl.AddCircleFilled(center + new Vector2(-r * 0.92f, -r * 0.45f), r, colour);
        dl.AddCircleFilled(center + new Vector2(r * 0.92f, -r * 0.45f), r, colour);
        Fill(dl, center + new Vector2(-r * 1.78f, -r * 0.02f), center + new Vector2(r * 1.78f, -r * 0.02f), center + new Vector2(0, r * 1.95f), colour);
    }

    private static void Zed(ImDrawListPtr dl, Vector2 c, float r, uint colour, float line)
    {
        dl.AddLine(c + new Vector2(-r, -r), c + new Vector2(r, -r), colour, line);
        dl.AddLine(c + new Vector2(r, -r), c + new Vector2(-r, r), colour, line);
        dl.AddLine(c + new Vector2(-r, r), c + new Vector2(r, r), colour, line);
    }

    private static void Triangle(ImDrawListPtr dl, Vector2 a, Vector2 b, Vector2 c, uint fill, uint outline, float line)
    {
        Fill(dl, a, b, c, fill);
        dl.AddLine(a, b, outline, line);
        dl.AddLine(b, c, outline, line);
        dl.AddCircleFilled(b, line * 0.6f, outline);
    }

    private static void Quad(ImDrawListPtr dl, Vector2 a, Vector2 b, Vector2 c, Vector2 d, uint fill, uint outline, float line)
    {
        dl.AddQuadFilled(a, b, c, d, fill);
        dl.AddQuad(a, b, c, d, outline, line);
    }

    /// <summary>ImGui only smooths edges when the corners run clockwise, so swap them if needed.</summary>
    private static void Fill(ImDrawListPtr dl, Vector2 a, Vector2 b, Vector2 c, uint colour)
    {
        var clockwise = ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X)) > 0;
        dl.AddTriangleFilled(a, clockwise ? b : c, clockwise ? c : b, colour);
    }

    private static void Curve(ImDrawListPtr dl, Vector2 a, Vector2 b, Vector2 c, Vector2 d, uint colour, float line) =>
        dl.AddBezierCubic(a, b, c, d, colour, line);

    private static void Ellipse(ImDrawListPtr dl, Vector2 center, Vector2 radius, uint fill, uint outline = 0, float line = 0, float angle = 0)
    {
        const int steps = 32;
        var (tiltSin, tiltCos) = MathF.SinCos(angle);
        Span<Vector2> points = stackalloc Vector2[steps];
        for (var i = 0; i < steps; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / steps);
            var (x, y) = (cos * radius.X, sin * radius.Y);
            points[i] = center + new Vector2((x * tiltCos) - (y * tiltSin), (x * tiltSin) + (y * tiltCos));
        }

        dl.AddConvexPolyFilled(ref points[0], steps, fill);
        if (line > 0) dl.AddPolyline(ref points[0], steps, outline, ImDrawFlags.Closed, line);
    }
}
