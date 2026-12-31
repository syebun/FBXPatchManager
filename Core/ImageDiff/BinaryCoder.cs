using System;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// 二値の算術符号。1ビットごとに「1である確率」（16bit）を渡して、書く（符号化）か読む（復号）。
    /// 符号化と復号でモデルの処理を共用できるように、どちらもCodeで扱う。
    /// </summary>
    internal sealed unsafe class BinaryCoder
    {
        readonly bool _decode;
        readonly byte[] _input;
        readonly int _end;
        byte[] _output;
        int _position;
        uint _low;
        uint _high = uint.MaxValue;
        uint _value;

        public bool IsDecoder => _decode;

        /// <summary>符号化用。</summary>
        public BinaryCoder()
        {
            _output = new byte[1 << 16];
        }

        /// <summary>復号用。dataのoffsetからlengthバイトを読む。</summary>
        public BinaryCoder(byte[] data, int offset, int length)
        {
            _decode = true;
            _input = data;
            _position = offset;
            _end = offset + length;
            for (var i = 0; i < 4; i++) _value = (_value << 8) | NextByte();
        }

        /// <summary>1ビットを符号化（bitを書く）または復号（読んだ値を返す）する。pは1である確率（1〜65535）。</summary>
        public int Code(int bit, int p)
        {
            var mid = _low + (uint)(((ulong)(_high - _low) * (uint)p) >> 16);
            if (_decode) bit = _value <= mid ? 1 : 0;
            if (bit != 0) _high = mid;
            else _low = mid + 1;
            while (((_low ^ _high) & 0xff000000) == 0) Shift();
            return bit;
        }

        void Shift()
        {
            if (_decode) _value = (_value << 8) | NextByte();
            else Write((byte)(_high >> 24));
            _low <<= 8;
            _high = (_high << 8) | 255;
        }

        // 終わりより先は0として読む（壊れた差分でも範囲外を読まない）。
        uint NextByte() => _position < _end ? _input[_position++] : 0u;

        void Write(byte value)
        {
            if (_position == _output.Length) Array.Resize(ref _output, _output.Length * 2);
            _output[_position++] = value;
        }

        /// <summary>符号化を終えて、書いた内容を返す。</summary>
        public byte[] Finish()
        {
            for (var i = 0; i < 4; i++) Write((byte)(_low >> (24 - 8 * i)));
            var result = new byte[_position];
            Buffer.BlockCopy(_output, 0, result, 0, _position);
            return result;
        }
    }
}
