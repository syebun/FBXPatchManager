namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>
    /// HDiffPatchの rle0 デコーダ（patch.c の _rle0_decoder_add 相当）。
    /// 「0の連続の長さ」と「加算する値の列」が交互に並ぶ。0の区間は旧データをそのまま残し、
    /// 値の区間は旧データの各バイトに値を加算する（256で桁あふれ）。
    /// 1ステップの間、状態は複数のカバーにまたがって引き継がれる。
    /// </summary>
    public sealed class Rle0Decoder
    {
        readonly byte[] _code;
        int _position;
        readonly int _end;
        ulong _zeroLength;
        ulong _valueLength;
        bool _nextIsZero = true;

        public Rle0Decoder(byte[] code, int start, int end)
        {
            _code = code;
            _position = start;
            _end = end;
        }

        /// <summary>data[offset..offset+count) に差分値を加算する。</summary>
        public void Add(byte[] data, int offset, int count)
        {
            while (count > 0)
            {
                if (_zeroLength > 0)
                {
                    var n = (int)System.Math.Min(_zeroLength, (ulong)count);
                    _zeroLength -= (ulong)n;
                    offset += n;
                    count -= n;
                    continue;
                }

                if (_valueLength > 0)
                {
                    var n = (int)System.Math.Min(_valueLength, (ulong)count);
                    for (var i = 0; i < n; i++) data[offset + i] += _code[_position + i];
                    _position += n;
                    _valueLength -= (ulong)n;
                    offset += n;
                    count -= n;
                    continue;
                }

                if (_nextIsZero)
                {
                    _nextIsZero = false;
                    _zeroLength = VarInt.Read(_code, ref _position, _end);
                }
                else
                {
                    _nextIsZero = true;
                    _valueLength = VarInt.Read(_code, ref _position, _end);
                    if (_valueLength > (ulong)(_end - _position))
                        throw new FpmException(FpmErrorCode.E03DiffCorrupted, "rle value length exceeds buffer");
                }
            }
        }
    }
}
