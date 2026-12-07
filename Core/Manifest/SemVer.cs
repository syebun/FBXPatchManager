using System;

namespace Syebun.FbxPatchManager.Core.Manifest
{
    /// <summary>MAJOR.MINOR.PATCH（プレリリース表記は比較で無視する）。</summary>
    public readonly struct SemVer : IComparable<SemVer>
    {
        public int Major { get; }
        public int Minor { get; }
        public int Patch { get; }

        public SemVer(int major, int minor, int patch)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
        }

        public static bool TryParse(string text, out SemVer version)
        {
            version = default;
            if (string.IsNullOrEmpty(text)) return false;
            var core = text.Split('-', '+')[0];
            var parts = core.Split('.');
            if (parts.Length != 3) return false;
            if (!int.TryParse(parts[0], out var a) || !int.TryParse(parts[1], out var b) || !int.TryParse(parts[2], out var c))
                return false;
            if (a < 0 || b < 0 || c < 0) return false;
            version = new SemVer(a, b, c);
            return true;
        }

        public int CompareTo(SemVer other)
        {
            if (Major != other.Major) return Major.CompareTo(other.Major);
            if (Minor != other.Minor) return Minor.CompareTo(other.Minor);
            return Patch.CompareTo(other.Patch);
        }

        public override string ToString() => $"{Major}.{Minor}.{Patch}";
    }
}
