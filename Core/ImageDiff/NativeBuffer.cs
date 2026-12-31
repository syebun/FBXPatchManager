using System;
using System.Runtime.InteropServices;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// ネイティブメモリの領域。画像や符号化の表は1つで数十MBになるため、使い終わったらすぐ返せるように
    /// GCのヒープではなくここに置く（Unityのヒープは一度広がると縮まない）。
    /// </summary>
    internal sealed unsafe class NativeBuffer : IDisposable
    {
        IntPtr _pointer;

        public long Length { get; }
        public byte* Pointer => (byte*)_pointer;

        public NativeBuffer(long length, bool zero)
        {
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
            Length = length;
            _pointer = Marshal.AllocHGlobal(new IntPtr(Math.Max(length, 16)));
            if (length > 0) GC.AddMemoryPressure(length);
            if (zero) Fill(0);
        }

        /// <summary>全体を同じ値で埋める。</summary>
        public void Fill(byte value)
        {
            Fill((byte*)_pointer, Length, value);
        }

        public static void Fill(byte* p, long length, byte value)
        {
            var wide = value * 0x0101010101010101UL;
            var words = length >> 3;
            var q = (ulong*)p;
            for (long i = 0; i < words; i++) q[i] = wide;
            for (var i = words << 3; i < length; i++) p[i] = value;
        }

        public static void FillUInt32(uint* p, long count, uint value)
        {
            var wide = value | ((ulong)value << 32);
            var q = (ulong*)p;
            var pairs = count >> 1;
            for (long i = 0; i < pairs; i++) q[i] = wide;
            if ((count & 1) != 0) p[count - 1] = value;
        }

        public void Dispose()
        {
            Release();
            GC.SuppressFinalize(this);
        }

        ~NativeBuffer()
        {
            Release();
        }

        void Release()
        {
            if (_pointer == IntPtr.Zero) return;
            Marshal.FreeHGlobal(_pointer);
            _pointer = IntPtr.Zero;
            if (Length > 0) GC.RemoveMemoryPressure(Length);
        }
    }
}
