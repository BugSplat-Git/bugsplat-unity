using System;
using System.IO;
using System.Runtime.InteropServices;

namespace BugSplatUnity.Runtime.Replay
{
    internal sealed class ReplayFileSink : IReplaySink
    {
        private byte[] buffer = new byte[0];

        public string AttachmentPath { get; }

        public ReplayFileSink(string path)
        {
            AttachmentPath = path;
        }

        public void Attach(IntPtr blob, int size)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AttachmentPath));

            using (var file = Open(FileMode.Create))
            {
                file.SetLength(size);
                Copy(file, blob, 0, Marshal.ReadInt32(blob, Bsr1.DataOffsetField));
            }
        }

        public void FrameWritten(IntPtr blob, int slotOffset, int slotBytes, int entryOffset)
        {
            using (var file = Open(FileMode.Open))
            {
                Copy(file, blob, slotOffset, slotBytes);
                Copy(file, blob, entryOffset, Bsr1.DirectoryEntrySize);
            }
        }

        private FileStream Open(FileMode mode)
        {
            return new FileStream(AttachmentPath, mode, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }

        private void Copy(FileStream file, IntPtr blob, int offset, int count)
        {
            const int chunk = 256 * 1024;
            if (buffer.Length < Math.Min(count, chunk))
            {
                buffer = new byte[Math.Min(count, chunk)];
            }

            file.Seek(offset, SeekOrigin.Begin);
            for (var done = 0; done < count; done += buffer.Length)
            {
                var length = Math.Min(buffer.Length, count - done);
                Marshal.Copy(blob + offset + done, buffer, 0, length);
                file.Write(buffer, 0, length);
            }
        }
    }
}
