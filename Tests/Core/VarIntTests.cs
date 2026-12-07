using NUnit.Framework;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Tests
{
    public class VarIntTests
    {
        [TestCase(new byte[] { 0x00 }, 0UL)]
        [TestCase(new byte[] { 0x7F }, 127UL)]
        [TestCase(new byte[] { 0x81, 0x00 }, 128UL)]
        [TestCase(new byte[] { 0x82, 0x2C }, 300UL)]
        public void Read_DecodesBigEndianGroups(byte[] bytes, ulong expected)
        {
            var pos = 0;
            Assert.AreEqual(expected, VarInt.Read(bytes, ref pos, bytes.Length));
            Assert.AreEqual(bytes.Length, pos);
        }

        [Test]
        public void Read_TruncatedThrowsE03()
        {
            var bytes = new byte[] { 0x81 };
            var pos = 0;
            var e = Assert.Throws<FpmException>(() => VarInt.Read(bytes, ref pos, bytes.Length));
            Assert.AreEqual(FpmErrorCode.E03DiffCorrupted, e.Code);
        }

        [Test]
        public void Read_TooLongThrowsE03()
        {
            var bytes = new byte[11];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = 0xFF;
            var pos = 0;
            Assert.Throws<FpmException>(() => VarInt.Read(bytes, ref pos, bytes.Length));
        }

        [Test]
        public void ReadWithTag_SplitsSignAndValue()
        {
            // tag=1, 6ビットの値 5、続きなし
            var bytes = new byte[] { 0x85 };
            var pos = 0;
            Assert.AreEqual(5UL, VarInt.ReadWithTag(bytes, ref pos, bytes.Length, 1, out var tag));
            Assert.AreEqual(1u, tag);

            // tag=0, 先頭 0x41（値1、続きあり）+ 0x00 → 1<<7 = 128
            bytes = new byte[] { 0x41, 0x00 };
            pos = 0;
            Assert.AreEqual(128UL, VarInt.ReadWithTag(bytes, ref pos, bytes.Length, 1, out tag));
            Assert.AreEqual(0u, tag);
        }
    }
}
