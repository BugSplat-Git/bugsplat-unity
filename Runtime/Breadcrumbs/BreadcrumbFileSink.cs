using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using BugSplatUnity.Runtime.Replay;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    // Keeps bugsplat-breadcrumbs.bsb on disk in step with the buffer for native crash reporters that read files.
    // The file is mapped into memory, so a breadcrumb costs a memory copy rather than a write call; the pages
    // belong to the operating system, which keeps them when the process crashes. Where mapping fails, a
    // background thread writes the file instead.
    internal sealed class BreadcrumbFileSink : IReplaySink
    {
        private readonly object gate = new object();
        private readonly object writeGate = new object();
        private byte[] buffer = new byte[0];
        private byte[] fileBuffer = new byte[0];
        private MemoryMappedFile map;
        private MemoryMappedViewAccessor view;
        private IntPtr mapped;
        private FileStream stream;
        private AutoResetEvent pending;
        private IntPtr blob;
        private int size;
        private int dirty;
        private Exception writeError;
        private Thread worker;
        private volatile bool closed;

        public string AttachmentPath { get; }

        public bool Mapped => mapped != IntPtr.Zero;

        internal bool ForceWriteBehind { get; set; }

        internal bool IsOpen => map != null || stream != null;

        internal void FailWritesForTests(Exception error)
        {
            Volatile.Write(ref writeError, error);
        }

        public BreadcrumbFileSink(string path)
        {
            AttachmentPath = path;
        }

        // Creates the file and maps it. Called by Attach, after any previous sink for the file is closed.
        public void Open(int length)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AttachmentPath));
            var file = new FileStream(AttachmentPath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            file.SetLength(length);

            try
            {
                if (ForceWriteBehind)
                {
                    throw new NotSupportedException("write-behind requested");
                }

                map = MemoryMappedFile.CreateFromFile(file, null, length, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, false);
                view = map.CreateViewAccessor(0, length, MemoryMappedFileAccess.ReadWrite);
                mapped = view.SafeMemoryMappedViewHandle.DangerousGetHandle() + (int)view.PointerOffset;
            }
            catch (Exception)
            {
                view?.Dispose();
                map?.Dispose();
                view = null;
                map = null;
                mapped = IntPtr.Zero;
                stream = file.CanWrite ? file : new FileStream(AttachmentPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                pending = new AutoResetEvent(false);
                worker = new Thread(WriteBehind) { IsBackground = true, Name = "BugSplat breadcrumbs" };
                worker.Start();
            }
        }

        public void Attach(IntPtr source, int length)
        {
            if (map == null && stream == null)
            {
                Open(length);
            }

            if (Mapped)
            {
                lock (gate)
                {
                    Copy(source, 0, length);
                }

                return;
            }

            size = length;
            Volatile.Write(ref blob, source);
            Signal();
        }

        public void FrameWritten(IntPtr source, int slotOffset, int slotBytes, int entryOffset)
        {
            if (!Mapped)
            {
                Signal();
                return;
            }

            lock (gate)
            {
                // Mark the slot in progress first, so a crash after the body but before the seq leaves an odd seq
                // that readers skip. Its checksum covers the committed seq, so the new entry would fail it under
                // the old seq anyway.
                var seq = Marshal.ReadInt32(source, entryOffset);
                Marshal.WriteInt32(mapped, entryOffset, unchecked(seq - 1));
                Thread.MemoryBarrier();
                Copy(source, slotOffset, slotBytes);
                Thread.MemoryBarrier();
                Marshal.WriteInt32(mapped, entryOffset, seq);
            }
        }

        // Copies a range outside the slots, such as a lane's written count.
        public void Mirror(IntPtr source, int offset, int count)
        {
            if (!Mapped)
            {
                Signal();
                return;
            }

            lock (gate)
            {
                Copy(source, offset, count);
            }
        }

        // Stops the write-behind thread, waiting for a write in progress, and releases the file. The caller has
        // already stopped calling this sink.
        public void Close()
        {
            closed = true;
            if (worker != null)
            {
                pending.Set();
                worker.Join();
                worker = null;
            }

            lock (writeGate)
            {
                try
                {
                    stream?.Dispose();
                }
                catch (IOException)
                {
                    // Disposing flushes, which fails again if a write did, on a full disk for example.
                }

                stream = null;
            }

            lock (gate)
            {
                mapped = IntPtr.Zero;
                view?.Dispose();
                map?.Dispose();
                view = null;
                map = null;
            }

            pending?.Dispose();
            pending = null;
        }

        // For tests: waits until the write-behind thread has written everything signalled so far.
        internal bool WaitForWriteBehind(int timeoutMs)
        {
            var deadline = Environment.TickCount + timeoutMs;
            while (Volatile.Read(ref dirty) != 0)
            {
                if (Environment.TickCount > deadline)
                {
                    return false;
                }

                Thread.Sleep(1);
            }

            lock (writeGate)
            {
                return true;
            }
        }

        private void Copy(IntPtr source, int offset, int count)
        {
            if (buffer.Length < count)
            {
                buffer = new byte[count];
            }

            Marshal.Copy(source + offset, buffer, 0, count);
            Marshal.Copy(buffer, 0, mapped + offset, count);
        }

        private void Signal()
        {
            // Thrown to the buffer, which then drops this sink and warns, rather than signalling a stopped thread.
            var error = Volatile.Read(ref writeError);
            if (error != null)
            {
                throw new IOException($"could not write {AttachmentPath}: {error.Message}", error);
            }

            Volatile.Write(ref dirty, 1);
            pending.Set();
        }

        private void WriteBehind()
        {
            while (true)
            {
                pending.WaitOne();
                if (closed)
                {
                    return;
                }

                lock (writeGate)
                {
                    while (Interlocked.Exchange(ref dirty, 0) != 0)
                    {
                        var source = Volatile.Read(ref blob);
                        if (source == IntPtr.Zero)
                        {
                            continue;
                        }

                        try
                        {
                            if (fileBuffer.Length < size)
                            {
                                fileBuffer = new byte[size];
                            }

                            // Read without the buffer's locks: a slot torn by a write in progress fails its checksum,
                            // and that write signals again once it is done.
                            Marshal.Copy(source, fileBuffer, 0, size);
                            stream.Seek(0, SeekOrigin.Begin);
                            stream.Write(fileBuffer, 0, size);
                            stream.Flush();
                        }
                        catch (Exception ex)
                        {
                            Volatile.Write(ref writeError, ex);
                            return;
                        }
                    }
                }
            }
        }
    }
}
