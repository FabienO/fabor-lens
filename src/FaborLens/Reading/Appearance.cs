using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace FaborLens;

/// <summary>Works out how a block of text looked on screen, so the translation can match it.</summary>
internal static class Appearance
{
    public static void Apply(Bitmap frame, TextBlockInfo block)
    {
        Rectangle r = Rectangle.Inflate(block.Rect, 3, 3);
        r.Intersect(new Rectangle(0, 0, frame.Width, frame.Height));
        if (r.Width < 4 || r.Height < 4)
        {
            block.Background = Color.White;
            block.Foreground = Color.FromArgb(17, 17, 17);
            return;
        }

        int stepX = Math.Max(1, r.Width / 60);
        int stepY = Math.Max(1, r.Height / 30);
        var left = new List<Color>();
        var right = new List<Color>();
        var top = new List<Color>();
        var bottom = new List<Color>();
        for (int x = r.Left; x < r.Right; x += stepX)
        {
            top.Add(frame.GetPixel(x, r.Top));
            bottom.Add(frame.GetPixel(x, r.Bottom - 1));
        }
        for (int y = r.Top; y < r.Bottom; y += stepY)
        {
            left.Add(frame.GetPixel(r.Left, y));
            right.Add(frame.GetPixel(r.Right - 1, y));
        }

        // The colour just outside the text is nearly always its background.
        Color overall = Dominant(left.Concat(right).Concat(top).Concat(bottom));
        Color l = Dominant(left), rt = Dominant(right), t = Dominant(top), b = Dominant(bottom);
        double horizontal = Distance(l, rt);
        double vertical = Distance(t, b);

        if (Math.Max(horizontal, vertical) > 28)
        {
            // The background changes across the box, so paint a matching gradient.
            block.Gradient = true;
            block.GradientHorizontal = horizontal >= vertical;
            block.Background = block.GradientHorizontal ? l : t;
            block.Background2 = block.GradientHorizontal ? rt : b;
        }
        else
        {
            block.Gradient = false;
            block.Background = overall;
            block.Background2 = overall;
        }

        Color middle = block.Gradient ? Mix(block.Background, block.Background2) : overall;
        block.Foreground = InkColour(frame, block.Rect, middle);
    }

    /// <summary>Finds the colour of the original text: the pixels inside the box that differ most from the background.</summary>
    private static Color InkColour(Bitmap frame, Rectangle rect, Color background)
    {
        Color fallback = Luminance(background) < 140 ? Color.White : Color.FromArgb(17, 17, 17);

        Rectangle r = rect;
        r.Intersect(new Rectangle(0, 0, frame.Width, frame.Height));
        if (r.Width < 4 || r.Height < 4) return fallback;

        int stepX = Math.Max(1, r.Width / 40);
        int stepY = Math.Max(1, r.Height / 12);
        var ink = new List<(double Distance, Color Colour)>();
        for (int y = r.Top; y < r.Bottom; y += stepY)
        {
            for (int x = r.Left; x < r.Right; x += stepX)
            {
                Color c = frame.GetPixel(x, y);
                double d = Distance(c, background);
                if (d > 70) ink.Add((d, c));
            }
        }
        if (ink.Count < 4) return fallback;

        // Average the strongest third; the rest are soft edges of letters.
        List<(double Distance, Color Colour)> strongest = ink.OrderByDescending(p => p.Distance).Take(Math.Max(3, ink.Count / 3)).ToList();
        int red = (int)strongest.Average(p => p.Colour.R);
        int green = (int)strongest.Average(p => p.Colour.G);
        int blue = (int)strongest.Average(p => p.Colour.B);
        Color result = Color.FromArgb(red, green, blue);

        // Keep the text readable if the sampled colour is too close to the background.
        return Math.Abs(Luminance(result) - Luminance(background)) < 70 ? fallback : result;
    }

    private static Color Dominant(IEnumerable<Color> colours)
    {
        var buckets = new Dictionary<int, (int Count, long R, long G, long B)>();
        foreach (Color c in colours)
        {
            int key = ((c.R >> 3) << 10) | ((c.G >> 3) << 5) | (c.B >> 3);
            buckets.TryGetValue(key, out var entry);
            buckets[key] = (entry.Count + 1, entry.R + c.R, entry.G + c.G, entry.B + c.B);
        }
        if (buckets.Count == 0) return Color.White;
        var best = buckets.Values.OrderByDescending(v => v.Count).First();
        return Color.FromArgb((int)(best.R / best.Count), (int)(best.G / best.Count), (int)(best.B / best.Count));
    }

    private static Color Mix(Color a, Color b) => Color.FromArgb((a.R + b.R) / 2, (a.G + b.G) / 2, (a.B + b.B) / 2);

    private static double Distance(Color a, Color b)
    {
        int dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    private static double Luminance(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
}
