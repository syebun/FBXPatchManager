using NUnit.Framework;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Tests
{
    public class Rle0DecoderTests
    {
        [Test]
        public void Add_AlternatesZeroAndValueRuns()
        {
            // 0を2個、値を2個（1, 2）、0を1個
            var code = new byte[] { 2, 2, 1, 2, 1 };
            var data = new byte[] { 10, 10, 10, 10, 10 };
            new Rle0Decoder(code, 0, code.Length).Add(data, 0, data.Length);
            CollectionAssert.AreEqual(new byte[] { 10, 10, 11, 12, 10 }, data);
        }

        [Test]
        public void Add_KeepsStateAcrossCalls()
        {
            var code = new byte[] { 1, 3, 1, 1, 1 };
            var a = new byte[] { 0, 0 };
            var b = new byte[] { 0, 0 };
            var decoder = new Rle0Decoder(code, 0, code.Length);
            decoder.Add(a, 0, 2);
            decoder.Add(b, 0, 2);
            CollectionAssert.AreEqual(new byte[] { 0, 1 }, a);
            CollectionAssert.AreEqual(new byte[] { 1, 1 }, b);
        }

        [Test]
        public void Add_WrapsAround256()
        {
            var code = new byte[] { 0, 1, 2 };
            var data = new byte[] { 255 };
            new Rle0Decoder(code, 0, code.Length).Add(data, 0, 1);
            Assert.AreEqual(1, data[0]);
        }

        [Test]
        public void Add_ValueRunBeyondBufferThrowsE03()
        {
            var code = new byte[] { 0, 9, 1 };
            var data = new byte[4];
            var e = Assert.Throws<FpmException>(() => new Rle0Decoder(code, 0, code.Length).Add(data, 0, 4));
            Assert.AreEqual(FpmErrorCode.E03DiffCorrupted, e.Code);
        }
    }
}
