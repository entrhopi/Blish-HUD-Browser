using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Browser {

    /// <summary>
    /// Reusable RGBA pixel buffer for a decoded screencast frame.
    /// </summary>
    internal sealed class FrameBuffer {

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
    /// Decodes JPEG screencast frames into RGBA buffers suitable for MonoGame's Texture2D.SetData.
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
                        CopyBgraToRgba(data, target.Pixels, width, height);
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

        private static unsafe void CopyBgraToRgba(BitmapData source, byte[] destination, int width, int height) {
            fixed (byte* destinationBase = destination) {
                byte* sourceRow = (byte*)source.Scan0;

                for (int y = 0; y < height; y++) {
                    byte* sourcePixel = sourceRow;
                    byte* destinationPixel = destinationBase + (long)y * width * 4;

                    for (int x = 0; x < width; x++) {
                        // GDI+ Format32bppArgb is BGRA in memory; MonoGame SurfaceFormat.Color expects RGBA.
                        destinationPixel[0] = sourcePixel[2];
                        destinationPixel[1] = sourcePixel[1];
                        destinationPixel[2] = sourcePixel[0];
                        destinationPixel[3] = 255;

                        sourcePixel      += 4;
                        destinationPixel += 4;
                    }

                    sourceRow += source.Stride;
                }
            }
        }

    }

}
