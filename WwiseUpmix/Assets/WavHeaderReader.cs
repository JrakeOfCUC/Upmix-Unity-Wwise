using System;
using System.IO;
using System.Text;

internal readonly struct WavInfo
{
    public readonly bool Valid;
    public readonly string Error;
    public readonly ushort AudioFormat;
    public readonly ushort Channels;
    public readonly int SampleRate;
    public readonly ushort BitsPerSample;
    public readonly long NumFrames;
    public readonly int DurationMs;

    public WavInfo(bool valid, string error, ushort audioFormat = 0, ushort channels = 0,
        int sampleRate = 0, ushort bitsPerSample = 0, long numFrames = 0, int durationMs = 0)
    {
        Valid = valid;
        Error = error;
        AudioFormat = audioFormat;
        Channels = channels;
        SampleRate = sampleRate;
        BitsPerSample = bitsPerSample;
        NumFrames = numFrames;
        DurationMs = durationMs;
    }

    public string FormatSummary()
    {
        if (!Valid) return Error ?? "无效 WAV";
        string kind = AudioFormat == 3 ? "Float" : "PCM";
        TimeSpan span = TimeSpan.FromMilliseconds(DurationMs);
        string len = span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{span.Minutes:D2}:{span.Seconds:D2}.{span.Milliseconds / 100}";
        return $"{len} | {SampleRate / 1000.0:0.#}kHz {Channels}ch {BitsPerSample}bit {kind}";
    }
}

internal static class WavHeaderReader
{
    private static readonly byte[] GuidPcm =
        { 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 };
    private static readonly byte[] GuidFloat =
        { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 };

    public static WavInfo Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new WavInfo(false, "文件不存在");

        try
        {
            var fi = new FileInfo(path);
            long fileSize = fi.Length;
            if (fileSize < 44) return new WavInfo(false, "文件过小或已损坏");

            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var br = new BinaryReader(fs, Encoding.ASCII))
            {
                string riff = new string(br.ReadChars(4));
                br.ReadUInt32(); // riff size
                string wave = new string(br.ReadChars(4));
                if (riff != "RIFF" || wave != "WAVE")
                    return new WavInfo(false, "不是有效的 RIFF/WAVE 音频文件");

                bool fmtFound = false, dataFound = false;
                ushort audioFormat = 0, channels = 0, blockAlign = 0, bits = 0;
                int sampleRate = 0;
                uint dataSize = 0;
                long dataOffset = 0;

                long pos = 12;
                while (pos + 8 <= fileSize)
                {
                    fs.Seek(pos, SeekOrigin.Begin);
                    string chunkId = new string(br.ReadChars(4));
                    uint chunkSize = br.ReadUInt32();
                    long chunkDataPos = pos + 8;

                    if (chunkId == "fmt ")
                    {
                        if (chunkSize < 16 || chunkDataPos + chunkSize > fileSize)
                            return new WavInfo(false, "WAV fmt 块不完整");
                        audioFormat = br.ReadUInt16();
                        channels = br.ReadUInt16();
                        sampleRate = (int)br.ReadUInt32();
                        br.ReadUInt32(); // byte rate
                        blockAlign = br.ReadUInt16();
                        bits = br.ReadUInt16();
                        if (audioFormat == 0xFFFE)
                        {
                            if (chunkSize < 40) return new WavInfo(false, "扩展 WAV fmt 块不完整");
                            fs.Seek(chunkDataPos + 24, SeekOrigin.Begin);
                            byte[] subFormat = br.ReadBytes(16);
                            if (BytesEqual(subFormat, GuidPcm)) audioFormat = 1;
                            else if (BytesEqual(subFormat, GuidFloat)) audioFormat = 3;
                            else return new WavInfo(false, "不支持的扩展 WAV 编码格式");
                        }
                        if (audioFormat != 1 && audioFormat != 3)
                            return new WavInfo(false, $"不支持的 WAV 编码格式：{audioFormat}");
                        fmtFound = true;
                    }
                    else if (chunkId == "data")
                    {
                        dataSize = chunkSize;
                        dataOffset = chunkDataPos;
                        dataFound = true;
                        if (fmtFound) break;
                    }

                    long nextPos = chunkDataPos + chunkSize + (chunkSize & 1u);
                    if (nextPos <= pos) break;
                    pos = nextPos;
                }

                if (!fmtFound || !dataFound)
                    return new WavInfo(false, "缺少 WAV fmt 或 data 数据块");
                if (channels < 1 || sampleRate <= 0 || blockAlign == 0 ||
                    (bits != 8 && bits != 16 && bits != 24 && bits != 32 && bits != 64))
                    return new WavInfo(false, "WAV 声道、采样率或位深参数无效");

                long available = Math.Max(0, fileSize - dataOffset);
                if (dataSize < blockAlign || available < blockAlign)
                    return new WavInfo(false, "WAV 音频数据为空");
                if (available < (long)(dataSize * 0.9))
                    return new WavInfo(false, "WAV 音频数据被截断");

                long effective = Math.Min(dataSize, available);
                long frames = effective / blockAlign;
                int durationMs = (int)Math.Round(frames * 1000.0 / sampleRate);
                if (durationMs <= 0) return new WavInfo(false, "WAV 时长为 0");

                return new WavInfo(true, null, audioFormat, channels, sampleRate, bits, frames, durationMs);
            }
        }
        catch (Exception ex)
        {
            return new WavInfo(false, "读取失败：" + ex.Message);
        }
    }

    private static bool BytesEqual(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
    }
}
