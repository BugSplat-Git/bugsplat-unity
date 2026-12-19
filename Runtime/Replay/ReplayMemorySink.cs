using System;

namespace BugSplatUnity.Runtime.Replay
{
    internal delegate bool AddMemoryAttachment(string fileName, IntPtr data, int size);

    internal sealed class ReplayMemorySink : INativeMemorySink
    {
        private readonly AddMemoryAttachment addMemoryAttachment;
        private readonly string fileName;
        private readonly Action<string> removeMemoryAttachment;

        public ReplayMemorySink(AddMemoryAttachment addMemoryAttachment, string fileName = Bsr1.FileName, Action<string> removeMemoryAttachment = null)
        {
            this.addMemoryAttachment = addMemoryAttachment;
            this.fileName = fileName;
            this.removeMemoryAttachment = removeMemoryAttachment;
        }

        // Takes the memory off the native reporter's attachments, where it supports that.
        public void Detach()
        {
            removeMemoryAttachment?.Invoke(fileName);
        }

        public string AttachmentPath => null;

        public void Attach(IntPtr blob, int size)
        {
            if (!addMemoryAttachment(fileName, blob, size))
            {
                throw new InvalidOperationException($"the native crash reporter did not accept {fileName}");
            }
        }

        public void FrameWritten(IntPtr blob, int slotOffset, int slotBytes, int entryOffset)
        {
        }
    }
}
