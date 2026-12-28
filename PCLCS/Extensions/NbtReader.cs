using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PCLCS;

/// <summary>
/// 轻量级 Minecraft NBT（含 GZip 压缩）只读解析器，用于解析 level.dat 等存档元数据。
/// </summary>
public static class NbtReader {

    public sealed class LevelDatInfo {
        public string LevelName { get; set; } = "";
        public int GameType { get; set; } = -1;
        public bool Hardcore { get; set; }
        public bool AllowCommands { get; set; }
        public long LastPlayed { get; set; }
        public long? Seed { get; set; }
        public string VersionName { get; set; } = "";

        public string GameModeDisplay {
            get {
                if (Hardcore) return "极限";
                return GameType switch {
                    0 => "生存",
                    1 => "创造",
                    2 => "冒险",
                    3 => "旁观",
                    _ => "未知"
                };
            }
        }
    }

    public static LevelDatInfo? ReadLevelDat(string levelDatPath) {
        if (!File.Exists(levelDatPath)) return null;
        try {
            byte[] raw = File.ReadAllBytes(levelDatPath);
            using var ms = new MemoryStream(raw);
            Stream source = ms;
            // 检测 GZip 魔数 (1F 8B)
            if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B) {
                source = new GZipStream(ms, CompressionMode.Decompress);
            }
            using var decoded = new MemoryStream();
            source.CopyTo(decoded);
            if (!ReferenceEquals(source, ms)) source.Dispose();
            decoded.Position = 0;

            var root = ReadRootCompound(decoded);
            if (root is null) return null;

            Dictionary<string, object?> data = root;
            if (root.TryGetValue("Data", out var dataObj) && dataObj is Dictionary<string, object?> dataDict) {
                data = dataDict;
            }

            var info = new LevelDatInfo();
            if (data.TryGetValue("LevelName", out var ln) && ln is string sName) info.LevelName = sName;
            if (data.TryGetValue("GameType", out var gt) && gt is int iGt) info.GameType = iGt;
            if (data.TryGetValue("hardcore", out var hc) && hc is sbyte bHc) info.Hardcore = bHc != 0;
            if (data.TryGetValue("allowCommands", out var ac) && ac is sbyte bAc) info.AllowCommands = bAc != 0;
            if (data.TryGetValue("LastPlayed", out var lp) && lp is long lLp) info.LastPlayed = lLp;

            // 1.16+ 种子位于 Data.WorldGenSettings.seed，旧版位于 Data.RandomSeed
            if (data.TryGetValue("WorldGenSettings", out var wgs) && wgs is Dictionary<string, object?> wgsDict &&
                wgsDict.TryGetValue("seed", out var modernSeed) && modernSeed is long lModern) {
                info.Seed = lModern;
            } else if (data.TryGetValue("RandomSeed", out var legacySeed) && legacySeed is long lLegacy) {
                info.Seed = lLegacy;
            }

            if (data.TryGetValue("Version", out var ver) && ver is Dictionary<string, object?> verDict &&
                verDict.TryGetValue("Name", out var verName) && verName is string sVer) {
                info.VersionName = sVer;
            }

            return info;
        } catch {
            return null;
        }
    }

    private static Dictionary<string, object?>? ReadRootCompound(Stream s) {
        int tagType = s.ReadByte();
        if (tagType != 10) return null; // TAG_Compound
        _ = ReadString(s);
        return ReadCompound(s);
    }

    private static Dictionary<string, object?> ReadCompound(Stream s) {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        while (true) {
            int type = s.ReadByte();
            if (type <= 0) break; // TAG_End or EOF
            string name = ReadString(s);
            object? val = ReadPayload(s, type);
            dict[name] = val;
        }
        return dict;
    }

    private static object? ReadPayload(Stream s, int type) {
        switch (type) {
            case 1: return (sbyte)s.ReadByte();
            case 2: return ReadInt16BE(s);
            case 3: return ReadInt32BE(s);
            case 4: return ReadInt64BE(s);
            case 5: {
                byte[] b = ReadExact(s, 4);
                Array.Reverse(b);
                return BitConverter.ToSingle(b, 0);
            }
            case 6: {
                byte[] b = ReadExact(s, 8);
                Array.Reverse(b);
                return BitConverter.ToDouble(b, 0);
            }
            case 7: {
                int len = ReadInt32BE(s);
                if (len < 0) return Array.Empty<byte>();
                SkipBytes(s, len);
                return null;
            }
            case 8: return ReadString(s);
            case 9: {
                int elemType = s.ReadByte();
                int len = ReadInt32BE(s);
                for (int i = 0; i < len; i++) {
                    _ = ReadPayload(s, elemType);
                }
                return null;
            }
            case 10: return ReadCompound(s);
            case 11: {
                int len = ReadInt32BE(s);
                if (len > 0) SkipBytes(s, len * 4L);
                return null;
            }
            case 12: {
                int len = ReadInt32BE(s);
                if (len > 0) SkipBytes(s, len * 8L);
                return null;
            }
            default:
                throw new InvalidDataException($"Unknown NBT tag type: {type}");
        }
    }

    private static string ReadString(Stream s) {
        int len = ReadUInt16BE(s);
        if (len == 0) return "";
        byte[] buf = ReadExact(s, len);
        return Encoding.UTF8.GetString(buf);
    }

    private static ushort ReadUInt16BE(Stream s) {
        byte[] b = ReadExact(s, 2);
        return (ushort)((b[0] << 8) | b[1]);
    }

    private static short ReadInt16BE(Stream s) => (short)ReadUInt16BE(s);

    private static int ReadInt32BE(Stream s) {
        byte[] b = ReadExact(s, 4);
        return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
    }

    private static long ReadInt64BE(Stream s) {
        byte[] b = ReadExact(s, 8);
        return ((long)b[0] << 56) | ((long)b[1] << 48) | ((long)b[2] << 40) | ((long)b[3] << 32) |
               ((long)b[4] << 24) | ((long)b[5] << 16) | ((long)b[6] << 8) | b[7];
    }

    private static byte[] ReadExact(Stream s, int count) {
        byte[] buf = new byte[count];
        int offset = 0;
        while (offset < count) {
            int read = s.Read(buf, offset, count - offset);
            if (read <= 0) throw new EndOfStreamException();
            offset += read;
        }
        return buf;
    }

    private static void SkipBytes(Stream s, long count) {
        if (s.CanSeek) {
            s.Seek(count, SeekOrigin.Current);
            return;
        }
        byte[] scratch = new byte[4096];
        long remaining = count;
        while (remaining > 0) {
            int toRead = (int)Math.Min(scratch.Length, remaining);
            int read = s.Read(scratch, 0, toRead);
            if (read <= 0) throw new EndOfStreamException();
            remaining -= read;
        }
    }
}
