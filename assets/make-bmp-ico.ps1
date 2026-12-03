param(
    [string]$Src = "E:\DSH\projects\md-viewer\assets\mdviewer.ico",
    [string]$Dst = "E:\DSH\projects\md-viewer\assets\mdviewer-bmp.ico"
)

Add-Type -AssemblyName System.Drawing

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class BmpIco
{
    static void W16(byte[] b, int o, int v) { b[o] = (byte)v; b[o+1] = (byte)(v >> 8); }
    static void W32(byte[] b, int o, int v) {
        b[o] = (byte)v; b[o+1] = (byte)(v >> 8); b[o+2] = (byte)(v >> 16); b[o+3] = (byte)(v >> 24);
    }

    static byte[] MakeDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int maskStride = ((w + 31) / 32) * 4;
        int xorSize = w * h * 4;
        int maskSize = maskStride * h;
        byte[] buf = new byte[40 + xorSize + maskSize];

        W32(buf, 0, 40);
        W32(buf, 4, w);
        W32(buf, 8, h * 2);
        W16(buf, 12, 1);
        W16(buf, 14, 32);
        W32(buf, 16, 0);
        W32(buf, 20, xorSize + maskSize);

        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                IntPtr srcRow = IntPtr.Add(data.Scan0, y * data.Stride);
                int dstRow = 40 + (h - 1 - y) * w * 4;
                Marshal.Copy(srcRow, buf, dstRow, w * 4);
            }
        }
        finally { bmp.UnlockBits(data); }

        return buf;
    }

    public static void Convert(string srcPath, string dstPath)
    {
        byte[] src = File.ReadAllBytes(srcPath);
        int count = BitConverter.ToUInt16(src, 4);

        var frames = new List<byte[]>();
        var sizes = new List<int>();

        for (int i = 0; i < count; i++)
        {
            int off = 6 + i * 16;
            int w = src[off] == 0 ? 256 : src[off];
            int h = src[off + 1] == 0 ? 256 : src[off + 1];
            int size = (int)BitConverter.ToUInt32(src, off + 8);
            int dataOff = (int)BitConverter.ToUInt32(src, off + 12);

            byte[] png = new byte[size];
            Array.Copy(src, dataOff, png, 0, size);
            bool isPng = size > 8 && png[0] == 0x89 && png[1] == 0x50;

            if (isPng)
            {
                using (var bmp = new Bitmap(new MemoryStream(png)))
                {
                    byte[] dib = MakeDib(bmp);
                    frames.Add(dib);
                    sizes.Add(w << 16 | h);
                }
            }
            else
            {
                frames.Add(png);
                sizes.Add(w << 16 | h);
            }
        }

        int header = 6 + frames.Count * 16;
        int total = header;
        for (int i = 0; i < frames.Count; i++) total += frames[i].Length;

        byte[] outBytes = new byte[total];
        W16(outBytes, 0, 0);
        W16(outBytes, 2, 1);
        W16(outBytes, 4, frames.Count);

        int offset = header;
        for (int i = 0; i < frames.Count; i++)
        {
            int e = 6 + i * 16;
            int w = (sizes[i] >> 16) & 0xFF; if (w == 256) w = 0;
            int h = sizes[i] & 0xFF; if (h == 256) h = 0;
            outBytes[e] = (byte)w;
            outBytes[e + 1] = (byte)h;
            outBytes[e + 2] = 0;
            outBytes[e + 3] = 0;
            W16(outBytes, e + 4, 1);
            W16(outBytes, e + 6, 32);
            W32(outBytes, e + 8, frames[i].Length);
            W32(outBytes, e + 12, offset);

            Array.Copy(frames[i], 0, outBytes, offset, frames[i].Length);
            offset += frames[i].Length;
        }

        File.WriteAllBytes(dstPath, outBytes);
    }
}
'@

[BmpIco]::Convert($Src, $Dst)
Write-Output "written: $Dst"