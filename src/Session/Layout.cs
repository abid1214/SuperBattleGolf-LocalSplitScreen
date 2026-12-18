using System.Collections.Generic;
using SbgSplitScreen.Platform;

namespace SbgSplitScreen.Session
{
    public enum TwoPlayerLayout
    {
        /// <summary>Two halves stacked vertically (each very wide, e.g. 1920x540).</summary>
        TopBottom,
        /// <summary>Two halves next to each other (each tall, e.g. 960x1080).</summary>
        SideBySide,
    }

    public enum ThreePlayerLayout
    {
        /// <summary>Player 1 gets the whole top half; players 2 and 3 share the bottom half.</summary>
        WideTop,
        /// <summary>2x2 grid; the bottom-right quarter is left black.</summary>
        Grid,
    }

    internal static class Layout
    {
        /// <summary>Screen regions for each player (index 0 = player 1), plus any unused region to black out.</summary>
        public static List<PixelRect> Compute(int players, PixelRect area, TwoPlayerLayout two, ThreePlayerLayout three, out PixelRect unused)
        {
            unused = default;
            var rects = new List<PixelRect>();
            int halfW = area.Width / 2, halfH = area.Height / 2;
            int restW = area.Width - halfW, restH = area.Height - halfH;

            PixelRect tl = new PixelRect(area.X, area.Y, halfW, halfH);
            PixelRect tr = new PixelRect(area.X + halfW, area.Y, restW, halfH);
            PixelRect bl = new PixelRect(area.X, area.Y + halfH, halfW, restH);
            PixelRect br = new PixelRect(area.X + halfW, area.Y + halfH, restW, restH);

            switch (players)
            {
                case 1:
                    rects.Add(area);
                    break;
                case 2:
                    if (two == TwoPlayerLayout.SideBySide)
                    {
                        rects.Add(new PixelRect(area.X, area.Y, halfW, area.Height));
                        rects.Add(new PixelRect(area.X + halfW, area.Y, restW, area.Height));
                    }
                    else
                    {
                        rects.Add(new PixelRect(area.X, area.Y, area.Width, halfH));
                        rects.Add(new PixelRect(area.X, area.Y + halfH, area.Width, restH));
                    }
                    break;
                case 3:
                    if (three == ThreePlayerLayout.WideTop)
                    {
                        rects.Add(new PixelRect(area.X, area.Y, area.Width, halfH));
                        rects.Add(bl);
                        rects.Add(br);
                    }
                    else
                    {
                        rects.Add(tl);
                        rects.Add(tr);
                        rects.Add(bl);
                        unused = br;
                    }
                    break;
                default:
                    rects.Add(tl);
                    rects.Add(tr);
                    rects.Add(bl);
                    rects.Add(br);
                    break;
            }
            return rects;
        }
    }
}
