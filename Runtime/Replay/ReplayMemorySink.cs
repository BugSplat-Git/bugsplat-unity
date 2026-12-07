using System;

namespace BugSplatUnity.Runtime.Replay
{
    internal delegate bool AddMemoryAttachment(string fileName, IntPtr data, int size);

    internal sealed class ReplayMemorySink : IReplaySink
    {
        private readonly AddMemoryAttachment addMemoryAttachment;

        public ReplayMemorySink(AddMemoryAttachment addMemoryAttachment)
        {
            this.addMemoryAttachment = addMemoryAttachment;
        }

        public string AttachmentPath => null;

        public void Attach(IntPtr blob, int size)
        {
            if (!addMemoryAttachment(Bsr1.FileName, blob, size))
            {
                throw new InvalidOperationException("the native crash reporter did not accept the session replay buffer");
            }
        }

        public void FrameWritten(IntPtr blob, int slotOffset, int slotBytes, int entryOffset)
        {
        }
    }
}
