using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Browser {

    /// <summary>
    /// Reusable BGRX pixel buffer for a decoded screencast frame.
    /// </summary>
    public sealed class FrameBuffer {

        public byte[] Pixels = Array.Empty<byte>();

        public int Width { get; private set; }

        public int Height { get; private set; }

        public void EnsureSize(int width, int height) {
            int required = checked(width * height * 4);
            if (this.Pixels.Length != required) {
                this.Pixels = new byte[required];
            }

            this.Width  = width;
            this.Height = height;
        }

    }

    /// <summary>
    /// Decodes JPEG screencast frames into BGRX buffers suitable for MonoGame's
    /// Texture2D.SetData with SurfaceFormat.Bgr32.
    /// </summary>
    internal static class FrameDecoder {

        public static bool TryDecode(byte[] encodedFrame, FrameBuffer target) {
            if (encodedFrame == null || encodedFrame.Length == 0) return false;

            try {
                using (var stream = new MemoryStream(encodedFrame, false))
                using (var bitmap = new Bitmap(stream)) {
                    int width  = bitmap.Width;
                    int height = bitmap.Height;
                    if (width <= 0 || height <= 0) return false;

                    target.EnsureSize(width, height);

                    BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                                                      ImageLockMode.ReadOnly,
                                                      PixelFormat.Format32bppArgb);

                    try {
                        CopyBgrRows(data, target.Pixels, width, height);
                    } finally {
                        bitmap.UnlockBits(data);
                    }

                    return true;
                }
            } catch {
                // Truncated or corrupt frames can occur while a tab is closing; skip them.
                return false;
            }
        }

        private static unsafe void CopyBgrRows(BitmapData source, byte[] destination, int width, int height) {
            int rowBytes = checked(width * 4);

            fixed (byte* destinationBase = destination) {
                byte* sourceRow = (byte*)source.Scan0;

                // GDI+ Format32bppArgb is BGRA in memory, while MonoGame SurfaceFormat.Bgr32
                // is BGRX (the fourth byte is ignored). Copy each row without channel swizzling.
                for (int y = 0; y < height; y++) {
                    byte* destinationRow = destinationBase + (long)y * rowBytes;
                    Buffer.MemoryCopy(sourceRow, destinationRow, rowBytes, rowBytes);
                    sourceRow += source.Stride;
                }
            }
        }

    }

}
