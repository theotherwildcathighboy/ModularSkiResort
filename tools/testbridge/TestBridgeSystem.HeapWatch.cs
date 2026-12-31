// Op "heapwatch": finds writes over the headers of small memory blocks of the Windows heap (native memory of the engine, Mono and drivers).
//   {op:"heapwatch", on:true|false}   a background thread reads the heaps again and again (off by default)
//   {op:"heapwatch", test:true}       damages the header of a block of its own, waits until a scan finds it, and repairs it
//   {op:"heapwatch"}                  the findings so far, and how long a scan takes
// Small blocks of one size stand in a row, and each header carries a running number and a value made from its address. A header that
// breaks the row between good neighbors was overwritten. Windows itself looks only when the block is freed, often not before the game quits.
// Read-only. A finding says between which two scans the write came; it does not say who made it.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    internal static unsafe class HeapWatch
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Region
        {
            public ulong Base, AllocationBase;
            public uint AllocationProtect, Pad;
            public ulong Size;
            public uint State, Protect, Type, Pad2;
        }

        [DllImport("kernel32")] private static extern UIntPtr VirtualQuery(IntPtr at, out Region region, UIntPtr size);
        [DllImport("kernel32")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr at, byte* to, UIntPtr size, out UIntPtr read);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] private static extern IntPtr GetProcessHeap();
        [DllImport("kernel32")] private static extern uint GetProcessHeaps(uint room, IntPtr* heaps);
        [DllImport("kernel32")] private static extern bool HeapValidate(IntPtr heap, uint flags, IntPtr block);
        [DllImport("kernel32")] private static extern IntPtr HeapAlloc(IntPtr heap, uint flags, UIntPtr size);
        [DllImport("kernel32")] private static extern bool HeapFree(IntPtr heap, uint flags, IntPtr block);

        private const int Part = 4 << 20, Overlap = 0x1000, MaxBlock = 0x400, MaxFound = 40;
        private const ulong TopOfHeaps = 0x7ff000000000;
        private const int FullEvery = 20;   // the scans between read only the allocations in which the last full scan saw small blocks

        internal static volatile bool s_On;
        internal static readonly object s_Lock = new object();
        internal static readonly JArray s_Found = new JArray();
        internal static int s_Scans, s_Blocks, s_Stale;
        internal static long s_LastMs, s_MaxMs, s_LastBytes;
        internal static string s_Error;
        private static Thread s_Thread;
        private static readonly HashSet<ulong> s_Known = new HashSet<ulong>();
        private static readonly HashSet<ulong> s_WithBlocks = new HashSet<ulong>();

        internal static void Set(bool on)
        {
            s_On = on;
            if (!on || (s_Thread != null && s_Thread.IsAlive))
                return;
            s_Thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "SkiTestBridge heapwatch" };
            s_Thread.Start();
        }

        private static void Run()
        {
            var buffer = new byte[Part];
            DateTime last = DateTime.Now;
            try
            {
                while (s_On)
                {
                    DateTime start = DateTime.Now;
                    var watch = Stopwatch.StartNew();
                    Scan(buffer, s_Scans % FullEvery == 0, last);
                    s_LastMs = watch.ElapsedMilliseconds;
                    s_MaxMs = Math.Max(s_MaxMs, s_LastMs);
                    s_Scans++;
                    last = start;
                    Thread.Sleep(500);
                }
            }
            catch (Exception e)
            {
                s_Error = e.ToString();
                Mod.Log.Error("HeapWatch stopped: " + e);
            }
        }

        private static void Scan(byte[] buffer, bool full, DateTime last)
        {
            if (full)
                s_WithBlocks.Clear();
            int blocks = 0;
            long bytes = 0;
            IntPtr self = GetCurrentProcess();
            fixed (byte* buf = buffer)
            {
                for (ulong at = 0x10000; at < TopOfHeaps && s_On;)
                {
                    if (VirtualQuery((IntPtr)(long)at, out Region r, (UIntPtr)(uint)sizeof(Region)) == UIntPtr.Zero)
                        break;
                    at = r.Base + r.Size;
                    // committed, private, plain read and write
                    if (r.State != 0x1000 || r.Type != 0x20000 || r.Protect != 4 || (!full && !s_WithBlocks.Contains(r.AllocationBase)))
                        continue;
                    int before = blocks;
                    for (ulong off = 0; off < r.Size; off += Part - Overlap)
                    {
                        ulong size = Math.Min(Part, r.Size - off);
                        if (!ReadProcessMemory(self, (IntPtr)(long)(r.Base + off), buf, (UIntPtr)size, out UIntPtr read) || read.ToUInt64() < MaxBlock)
                            break;
                        bytes += (long)size;
                        blocks += Look(buf, (int)read.ToUInt64(), r.Base + off, last);
                        if (size < Part)
                            break;
                    }
                    if (full && blocks > before)
                        s_WithBlocks.Add(r.AllocationBase);
                }
            }
            s_Blocks = blocks;
            s_LastBytes = bytes;
        }

        private static bool Good(byte* p) => p[15] >= 0x80 && p[15] <= 0xbf && p[14] == 0;
        private static int Key(byte* p, ulong at) => *(ushort*)(p + 8) ^ (int)((at >> 4) & 0xffff);

        /// <summary>The number of good rows of four headers. Reports a header in third place that is none.</summary>
        private static int Look(byte* buf, int size, ulong at, DateTime last)
        {
            int good = 0;
            for (int i = 0; i + 64 <= size; i += 16)
            {
                byte* p = buf + i;
                if (p[14] != 0 || (p[15] & 0xc0) != 0x80)
                    continue;
                int key = Key(p, at + (ulong)i);
                byte id = p[13];
                for (int s = 0x20; s <= MaxBlock && i + 3 * s + 16 <= size; s += 16)
                {
                    byte* b = p + s;
                    if (b[14] != 0 || (b[15] & 0xc0) != 0x80 || b[13] != (byte)(id + 1) || Key(b, at + (ulong)(i + s)) != key)
                        continue;
                    byte* d = b + 2 * s;
                    if (!Good(d) || d[13] != (byte)(id + 3) || Key(d, at + (ulong)(i + 3 * s)) != key)
                        break;
                    byte* c = b + s;
                    ulong where = at + (ulong)(i + 2 * s);
                    if (Good(c))
                        good++;
                    else if ((c[15] & 0xc0) != 0x80 && Key(c, where) == key)
                        Suspect(where, s, (byte)(id + 2), last);
                    break;
                }
            }
            return good;
        }

        private static void Suspect(ulong at, int size, byte number, DateTime last)
        {
            if (s_Known.Contains(at))
                return;
            Thread.Sleep(20);   // a block that changes just now is no finding
            const int Before = 0x60, All = 0x100;
            byte* now = stackalloc byte[All];
            if (!ReadProcessMemory(GetCurrentProcess(), (IntPtr)(long)(at - Before), now, (UIntPtr)All, out _) || (now[Before + 15] & 0xc0) == 0x80)
                return;
            s_Known.Add(at);
            if (!LiveBlock(at - (ulong)size) && !LiveBlock(at + (ulong)size) && !LiveBlock(at - 2 * (ulong)size))
            {
                s_Stale++;
                return;
            }
            var lines = new JArray();
            for (int i = 0; i < All; i += 16)
            {
                var line = new System.Text.StringBuilder((at - Before + (ulong)i).ToString("x") + ":");
                for (int k = 0; k < 16; k++)
                    line.Append(k % 4 == 0 ? " " : "").Append(now[i + k].ToString("x2"));
                lines.Add(line.ToString());
            }
            var row = new JObject { ["header"] = at.ToString("x"), ["size"] = size, ["number"] = number, ["after"] = last.ToString("HH:mm:ss.f"), ["seen"] = DateTime.Now.ToString("HH:mm:ss.f"), ["scan"] = s_Scans, ["memory"] = lines };
            lock (s_Lock)
                if (s_Found.Count < MaxFound)
                    s_Found.Add(row);
            Mod.Log.Error("HeapWatch: the header of a memory block was overwritten: " + row.ToString(Newtonsoft.Json.Formatting.None));
        }

        /// <summary>Is the header at this place one of a block in use? Memory that became part of a larger block still shows its old headers.</summary>
        private static bool LiveBlock(ulong header)
        {
            byte* h = stackalloc byte[16];
            if (!ReadProcessMemory(GetCurrentProcess(), (IntPtr)(long)header, h, (UIntPtr)16, out _) || !Good(h) || h[15] == 0x80)
                return false;
            IntPtr* heaps = stackalloc IntPtr[64];
            uint count = Math.Min(64, GetProcessHeaps(64, heaps));
            for (uint i = 0; i < count; i++)
                if (HeapValidate(heaps[i], 0, (IntPtr)(long)(header + 16)))
                    return true;
            return false;
        }

        /// <summary>Blocks of an own, so far unused size: they stand in a row. The header is whole again before the blocks are freed.</summary>
        internal static JObject Test()
        {
            const int Count = 400, Size = 0x1b8;
            IntPtr heap = GetProcessHeap();
            var blocks = new IntPtr[Count];
            var set = new HashSet<long>();
            for (int i = 0; i < Count; i++)
                set.Add((long)(blocks[i] = HeapAlloc(heap, 0, (UIntPtr)Size)));
            long pick = 0;
            foreach (IntPtr b in blocks)
                if (set.Contains((long)b - 0x1c0) && set.Contains((long)b - 0x380) && set.Contains((long)b + 0x1c0))
                    pick = (long)b;
            var said = new JObject { ["block"] = pick.ToString("x") };
            if (pick != 0)
            {
                int foundBefore = s_Found.Count;
                uint was = *(uint*)(pick - 4);
                *(uint*)(pick - 4) = 0;
                var watch = Stopwatch.StartNew();
                Scan(new byte[Part], true, DateTime.Now);
                *(uint*)(pick - 4) = was;
                said["found"] = s_Found.Count > foundBefore;
                said["ms"] = watch.ElapsedMilliseconds;
            }
            foreach (IntPtr b in blocks)
                HeapFree(heap, 0, b);
            return said;
        }
    }

    public partial class TestBridgeSystem
    {
        private static JObject HeapWatchCommand(JObject args)
        {
            JObject test = null;
            if ((bool?)args["test"] == true)
            {
                if (HeapWatch.s_On)
                    return new JObject { ["error"] = "heapwatch test: turn the watch off first" };
                HeapWatch.s_On = true;
                test = HeapWatch.Test();
                HeapWatch.s_On = false;
            }
            if (args["on"] != null)
                HeapWatch.Set((bool)args["on"]);
            JToken found;
            lock (HeapWatch.s_Lock)
                found = HeapWatch.s_Found.DeepClone();
            return new JObject
            {
                ["on"] = HeapWatch.s_On, ["scans"] = HeapWatch.s_Scans, ["blocks"] = HeapWatch.s_Blocks, ["stale"] = HeapWatch.s_Stale, ["megabytes"] = HeapWatch.s_LastBytes >> 20,
                ["lastMs"] = HeapWatch.s_LastMs, ["maxMs"] = HeapWatch.s_MaxMs, ["error"] = HeapWatch.s_Error, ["test"] = test, ["found"] = found,
            };
        }
    }
}
