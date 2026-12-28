using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace ConflictZoneLaunchCN
{
    // The retail disc uses 44.1/22.05 kHz. Keep the 1.5 sample rate and channel
    // count, but write PCM so playback does not need an MP3-in-WAVE ACM codec.
    internal static class PatchAudio
    {
        static readonly Lazy<Type> Decoder = new Lazy<Type>(delegate {
            // Load only the pinned managed decoder embedded by build.ps1, never
            // resolve a codec by searching the game folder or the system.
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NLayer.dll"))
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                return Assembly.Load(buffer.ToArray()).GetType("NLayer.MpegFile", true);
            }
        });

        internal static byte[] UnwrapMp3(byte[] wave)
        {
            if (wave.Length < 44 || BitConverter.ToUInt32(wave, 0) != 0x46464952 ||
                BitConverter.ToUInt32(wave, 4) != wave.Length - 8 ||
                BitConverter.ToUInt32(wave, 8) != 0x45564157) throw new InvalidDataException("RIFF/WAVE");
            bool mp3 = false;
            for (int p = 12; p <= wave.Length - 8; )
            {
                int tag = BitConverter.ToInt32(wave, p), size = BitConverter.ToInt32(wave, p + 4);
                p += 8;
                if (size < 0 || size > wave.Length - p) break;
                if (tag == 0x20746d66 && size >= 16) mp3 = BitConverter.ToUInt16(wave, p) == 0x55;
                if (tag == 0x61746164 && mp3 && size > 0)
                {
                    var frames = new byte[size];
                    Buffer.BlockCopy(wave, p, frames, 0, size);
                    return frames;
                }
                p += size + (size & 1);
            }
            throw new InvalidDataException("Missing MP3 data in WAVE / WAV 内缺少 MP3 音频");
        }

        static short Pcm(float sample)
        {
            float scaled = sample * 32768;
            if (scaled >= 32767) return 32767;
            if (scaled <= -32768) return -32768;
            return (short)(scaled < 0 ? scaled - 0.5f : scaled + 0.5f);
        }

        // Symmetric half-band low-pass before 2:1 decimation. Four frames
        // carry over at each side of the block so chunk edges remain continuous.
        static float Downsample(float[] x, int i, int stride)
        {
            return (16 * x[i] + 9 * (x[i-stride] + x[i+stride]) -
                    (x[i-3*stride] + x[i+3*stride])) / 32;
        }

        internal static void Convert(byte[] source, Stream output)
        {
            Type type = Decoder.Value;
            using (var input = new MemoryStream(source, false))
            using (var reader = (IDisposable)Activator.CreateInstance(type, input))
            using (var writer = new BinaryWriter(output, Encoding.ASCII, true))
            {
                int rate = (int)type.GetProperty("SampleRate").GetValue(reader, null);
                int channels = (int)type.GetProperty("Channels").GetValue(reader, null);
                if ((rate != 44100 && rate != 22050) || (channels != 1 && channels != 2))
                    throw new InvalidDataException("Unsupported MPEG format / 不支持的 MPEG 格式");
                var read = (Func<float[], int, int, int>)Delegate.CreateDelegate(
                    typeof(Func<float[], int, int, int>), reader, "ReadSamples");
                writer.Write(0x46464952); writer.Write(0); writer.Write(0x45564157);
                writer.Write(0x20746d66); writer.Write(16); writer.Write((short)1); writer.Write((short)2);
                writer.Write(22050); writer.Write(88200); writer.Write((short)4); writer.Write((short)16);
                writer.Write(0x61746164); writer.Write(0);
                int step = rate / 22050, pad = 4 * channels, offset = pad;
                var x = new float[16384 + pad * 2];
                var block = new byte[4 * x.Length];
                bool audible = false;
                while (true)
                {
                    int n = read(x, offset, x.Length - pad - offset);
                    if (n < 0 || n % channels != 0) throw new InvalidDataException("Invalid MP3 block");
                    int end = offset + n, stop = end;
                    if (n == 0) Array.Clear(x, end, pad);
                    else stop -= pad;
                    int i = pad, len = 0;
                    for (; i < stop; i += channels * step)
                    {
                        int right = i + channels - 1;
                        short l = Pcm(step == 2 ? Downsample(x, i, channels) : x[i]);
                        short r = Pcm(step == 2 ? Downsample(x, right, channels) : x[right]);
                        if (l != 0 || r != 0) audible = true;
                        block[len++] = (byte)l; block[len++] = (byte)(l >> 8);
                        block[len++] = (byte)r; block[len++] = (byte)(r >> 8);
                    }
                    writer.Write(block, 0, len);
                    if (n == 0) break;
                    offset = pad + end - i;
                    Array.Copy(x, i - pad, x, 0, offset);
                }
                int bytes = checked((int)output.Position - 44);
                if (!audible || bytes < 4) throw new InvalidDataException("Empty or silent audio / 解码结果为空或全静音");
                output.Position = 4; writer.Write(36 + bytes);
                output.Position = 40; writer.Write(bytes);
                output.Position = 44 + bytes;
            }
        }

        internal static bool IsPcm(string path, long expectedSize)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
                return r.BaseStream.Length == expectedSize && expectedSize > 44 && (expectedSize & 3) == 0 &&
                    r.ReadInt32() == 0x46464952 && r.ReadInt32() == expectedSize - 8 && r.ReadInt32() == 0x45564157 &&
                    r.ReadInt32() == 0x20746d66 && r.ReadInt32() == 16 && r.ReadInt16() == 1 && r.ReadInt16() == 2 &&
                    r.ReadInt32() == 22050 && r.ReadInt32() == 88200 && r.ReadInt16() == 4 && r.ReadInt16() == 16 &&
                    r.ReadInt32() == 0x61746164 && r.ReadInt32() == expectedSize - 44;
        }
    }
}
