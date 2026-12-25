using System;
using SharpDX;
using SharpDX.WIC;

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
    /// Texture2D.SetData with SurfaceFormat.Bgr32 using the Windows Imaging Component.
    /// </summary>
    internal sealed class FrameDecoder : IDisposable {

        private ImagingFactory _factory;

        public unsafe bool TryDecode(byte[] encodedFrame, FrameBuffer target) {
            if (encodedFrame == null || encodedFrame.Length == 0) return false;

            try {
                ImagingFactory factory = this.GetFactory();

                fixed (byte* encodedPointer = encodedFrame) {
                    using (var stream = new WICStream(factory, new DataPointer(encodedPointer, encodedFrame.Length)))
                    using (var decoder = new BitmapDecoder(factory, stream, DecodeOptions.CacheOnDemand))
                    using (BitmapFrameDecode frame = decoder.GetFrame(0)) {
                        Size2 size = frame.Size;
                        int width  = size.Width;
                        int height = size.Height;
                        if (width <= 0 || height <= 0) return false;

                        target.EnsureSize(width, height);
                        int stride = checked(width * 4);

                        if (frame.PixelFormat == PixelFormat.Format32bppBGR) {
                            frame.CopyPixels(target.Pixels, stride);
                        } else {
                            using (var converter = new FormatConverter(factory)) {
                                converter.Initialize(frame, PixelFormat.Format32bppBGR);
                                converter.CopyPixels(target.Pixels, stride);
                            }
                        }

                        return true;
                    }
                }
            } catch {
                // Truncated or corrupt frames can occur while a tab is closing; skip them.
                return false;
            }
        }

        private ImagingFactory GetFactory() {
            return this._factory ?? (this._factory = new ImagingFactory());
        }

        public void Dispose() {
            this._factory?.Dispose();
            this._factory = null;
        }

    }

}
