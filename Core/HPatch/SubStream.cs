using System;
using System.IO;

namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>親ストリームの一部分だけを読む、読み取り専用のストリーム。親は閉じない。</summary>
    public sealed class SubStream : Stream
    {
        readonly Stream _parent;
        readonly long _start;
        readonly long _length;
        long _position;

        public SubStream(Stream parent, long start, long length)
        {
            if (!parent.CanSeek) throw new ArgumentException("parent stream must be seekable", nameof(parent));
            if (start < 0 || length < 0 || start + length > parent.Length)
                throw new FpmException(FpmErrorCode.E03DiffCorrupted, "diff data range is out of file");
            _parent = parent;
            _start = start;
            _length = length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set
            {
                if (value < 0 || value > _length) throw new ArgumentOutOfRangeException(nameof(value));
                _position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = _length - _position;
            if (remaining <= 0) return 0;
            if (count > remaining) count = (int)remaining;
            _parent.Position = _start + _position;
            var read = _parent.Read(buffer, offset, count);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            switch (origin)
            {
                case SeekOrigin.Begin: Position = offset; break;
                case SeekOrigin.Current: Position = _position + offset; break;
                default: Position = _length + offset; break;
            }
            return _position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
