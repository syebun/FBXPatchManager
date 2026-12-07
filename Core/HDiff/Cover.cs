namespace Syebun.FbxPatchManager.Core.HDiff
{
    /// <summary>新データの [NewPos, NewPos+Length) を、旧データの [OldPos, ...) にRLEの差分値を足して作る区間。</summary>
    public readonly struct Cover
    {
        public readonly long OldPos;
        public readonly long NewPos;
        public readonly long Length;

        public Cover(long oldPos, long newPos, long length)
        {
            OldPos = oldPos;
            NewPos = newPos;
            Length = length;
        }

        public override string ToString() => $"old {OldPos} new {NewPos} len {Length}";
    }
}
