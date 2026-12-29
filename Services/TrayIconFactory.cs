using System.Runtime.InteropServices;

namespace MysticLite.Services;

/// <summary>
/// Draws the 32x32 tray HICON directly into a BGRA32 pixel buffer (zero GDI+ / System.Drawing dependency).
/// Shows the current light colour, or a hollow slashed ring when off.
/// </summary>
public static class TrayIconFactory
{
    private const int Size = 32;

    public static IntPtr CreateHandle(byte r, byte g, byte b, bool off)
    {
        byte[] pixels = RenderPixels(r, g, b, off);
        return CreateIconFromBgra(pixels, Size, Size);
    }

    public static void Destroy(IntPtr handle)
    {
        if (handle != IntPtr.Zero) DestroyIcon(handle);
    }

    /// <summary>Pure managed 32x32 BGRA32 anti-aliased rasterizer (top-down).</summary>
    internal static byte[] RenderPixels(byte r, byte g, byte b, bool off)
    {
        byte[] buf = new byte[Size * Size * 4];
        const float cx = (Size - 1) * 0.5f;
        const float cy = (Size - 1) * 0.5f;

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float dx = x - cx;
                float dy = y - cy;
                float dist = MathF.Sqrt(dx * dx + dy * dy);

                // Dark circular backing (radius 15)
                float bgAlpha = SmoothStep(15.2f, 14.2f, dist) * (235f / 255f);
                float pr = 22f * bgAlpha;
                float pg = 22f * bgAlpha;
                float pb = 28f * bgAlpha;
                float pa = bgAlpha;

                if (off)
                {
                    // Hollow ring (center radius 10, half-width 1.5)
                    float ringDist = MathF.Abs(dist - 10f) - 1.5f;
                    float ringCov = SmoothStep(0.6f, -0.6f, ringDist);

                    // Diagonal slash from (9, 23) to (23, 9), half-width 1.5
                    float slashDist = SegmentDistance(x, y, 9f, 23f, 23f, 9f) - 1.5f;
                    float slashCov = SmoothStep(0.6f, -0.6f, slashDist);

                    float fg = MathF.Max(ringCov, slashCov);
                    BlendOver(ref pr, ref pg, ref pb, ref pa, 120f, 130f, 150f, fg);
                }
                else
                {
                    // Filled colour circle (radius 11)
                    float fillCov = SmoothStep(11.3f, 10.3f, dist);
                    BlendOver(ref pr, ref pg, ref pb, ref pa, r, g, b, fillCov);

                    // Crisp light rim around radius 11
                    float rimDist = MathF.Abs(dist - 11f) - 0.75f;
                    float rimCov = SmoothStep(0.6f, -0.6f, rimDist) * (200f / 255f);
                    BlendOver(ref pr, ref pg, ref pb, ref pa, 248f, 250f, 252f, rimCov);
                }

                int idx = (y * Size + x) * 4;
                if (pa > 0.001f)
                {
                    buf[idx + 0] = (byte)Math.Clamp((int)MathF.Round(pb / pa), 0, 255);
                    buf[idx + 1] = (byte)Math.Clamp((int)MathF.Round(pg / pa), 0, 255);
                    buf[idx + 2] = (byte)Math.Clamp((int)MathF.Round(pr / pa), 0, 255);
                    buf[idx + 3] = (byte)Math.Clamp((int)MathF.Round(pa * 255f), 0, 255);
                }
            }
        }

        return buf;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
    {
        float vx = bx - ax, vy = by - ay;
        float wx = px - ax, wy = py - ay;
        float t = Math.Clamp((wx * vx + wy * vy) / (vx * vx + vy * vy), 0f, 1f);
        float dx = px - (ax + t * vx);
        float dy = py - (ay + t * vy);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static void BlendOver(ref float dr, ref float dg, ref float db, ref float da, float sr, float sg, float sb, float sa)
    {
        if (sa <= 0f) return;
        float inv = 1f - sa;
        dr = sr * sa + dr * inv;
        dg = sg * sa + dg * inv;
        db = sb * sa + db * inv;
        da = sa + da * inv;
    }

    private static IntPtr CreateIconFromBgra(byte[] bgra, int width, int height)
    {
        var bmi = new BITMAPV5HEADER
        {
            bV5Size = (uint)Marshal.SizeOf<BITMAPV5HEADER>(),
            bV5Width = width,
            bV5Height = -height, // negative = top-down DIB
            bV5Planes = 1,
            bV5BitCount = 32,
            bV5Compression = BI_BITFIELDS,
            bV5RedMask = 0x00FF0000,
            bV5GreenMask = 0x0000FF00,
            bV5BlueMask = 0x000000FF,
            bV5AlphaMask = 0xFF000000
        };

        IntPtr colorBmp = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        if (colorBmp == IntPtr.Zero || bits == IntPtr.Zero) return IntPtr.Zero;

        IntPtr maskBmp = CreateBitmap(width, height, 1, 1, IntPtr.Zero);
        try
        {
            Marshal.Copy(bgra, 0, bits, bgra.Length);
            var info = new ICONINFO { fIcon = true, hbmMask = maskBmp, hbmColor = colorBmp };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            DeleteObject(colorBmp);
            if (maskBmp != IntPtr.Zero) DeleteObject(maskBmp);
        }
    }

    private const uint BI_BITFIELDS = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPV5HEADER
    {
        public uint bV5Size;
        public int bV5Width;
        public int bV5Height;
        public ushort bV5Planes;
        public ushort bV5BitCount;
        public uint bV5Compression;
        public uint bV5SizeImage;
        public int bV5XPelsPerMeter;
        public int bV5YPelsPerMeter;
        public uint bV5ClrUsed;
        public uint bV5ClrImportant;
        public uint bV5RedMask;
        public uint bV5GreenMask;
        public uint bV5BlueMask;
        public uint bV5AlphaMask;
        public uint bV5CSType;
        public long bV5Endpoints0, bV5Endpoints1, bV5Endpoints2, bV5Endpoints3;
        public int bV5Endpoints4;
        public uint bV5GammaRed, bV5GammaGreen, bV5GammaBlue;
        public uint bV5Intent, bV5ProfileData, bV5ProfileSize, bV5Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPV5HEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
