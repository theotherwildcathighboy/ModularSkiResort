// WriterGuardTests - HubWriterGuard (R15): a raw hub writer that fails midway never leaves a cut object in the payload.
// IJsonWriter is stubbed below with the same members as Colossal.UI.Binding.IJsonWriter (the game DLL is net48; this host is not).

using System;
using System.Collections.Generic;
using System.Text;
using SkiResortMod.Systems;

namespace Colossal.UI.Binding
{
    public interface IJsonWriter
    {
        void TypeBegin(string name);
        void TypeEnd();
        void MapBegin(uint size);
        void MapEnd();
        void ArrayBegin(uint size);
        void ArrayEnd();
        void PropertyName(string name);
        void WriteNull();
        void Write(bool value);
        void Write(int value);
        void Write(uint value);
        void Write(long value);
        void Write(ulong value);
        void Write(float value);
        void Write(double value);
        void Write(string value);
        string debugName { get; }
    }
}

namespace BindingBatch
{
    using Colossal.UI.Binding;

    /// <summary>Writes every call as one text token: the "wire" the test compares.</summary>
    internal sealed class WireWriter : IJsonWriter
    {
        public readonly StringBuilder Wire = new StringBuilder();
        public string debugName => "wire";
        public void TypeBegin(string name) => Wire.Append("T(").Append(name).Append(')');
        public void TypeEnd() => Wire.Append("t;");
        public void MapBegin(uint size) => Wire.Append("M").Append(size).Append('(');
        public void MapEnd() => Wire.Append("m;");
        public void ArrayBegin(uint size) => Wire.Append("A").Append(size).Append('(');
        public void ArrayEnd() => Wire.Append("a;");
        public void PropertyName(string name) => Wire.Append('.').Append(name).Append('=');
        public void WriteNull() => Wire.Append("null;");
        public void Write(bool value) => Wire.Append("b").Append(value).Append(';');
        public void Write(int value) => Wire.Append("i").Append(value).Append(';');
        public void Write(uint value) => Wire.Append("u").Append(value).Append(';');
        public void Write(long value) => Wire.Append("l").Append(value).Append(';');
        public void Write(ulong value) => Wire.Append("U").Append(value).Append(';');
        public void Write(float value) => Wire.Append("f").Append(value.ToString("R")).Append(';');
        public void Write(double value) => Wire.Append("d").Append(value.ToString("R")).Append(';');
        public void Write(string value) => Wire.Append("s\"").Append(value).Append("\";");
    }

    /// <summary>Counts and drops: the cheapest possible real writer, so the guard overhead is not hidden by a slow sink.</summary>
    internal sealed class NullWriter : IJsonWriter
    {
        public long Calls;
        public string debugName => "null";
        public void TypeBegin(string name) => Calls++;
        public void TypeEnd() => Calls++;
        public void MapBegin(uint size) => Calls++;
        public void MapEnd() => Calls++;
        public void ArrayBegin(uint size) => Calls++;
        public void ArrayEnd() => Calls++;
        public void PropertyName(string name) => Calls++;
        public void WriteNull() => Calls++;
        public void Write(bool value) => Calls++;
        public void Write(int value) => Calls++;
        public void Write(uint value) => Calls++;
        public void Write(long value) => Calls++;
        public void Write(ulong value) => Calls++;
        public void Write(float value) => Calls++;
        public void Write(double value) => Calls++;
        public void Write(string value) => Calls++;
    }

    internal static class WriterGuardTests
    {
        /// <summary>A trailMap-shaped payload at Corwen scale (SYNTHETIC: the real writer needs the ECS world; the shape follows
        /// WriteTrailMap: 14 scalars, 60 trails of 12 scalars and 3 int arrays of 400, 8 lifts, 120 spots, a 4,096-char shade).</summary>
        private static void TrailMapLike(IJsonWriter w)
        {
            w.TypeBegin("SkiResortMod.TrailMapState");
            for (int p = 0; p < 13; p++) { w.PropertyName("p" + p); w.Write(p); }
            w.PropertyName("shade"); w.Write(new string('a', 4096));
            w.PropertyName("trails"); w.ArrayBegin(60u);
            for (int i = 0; i < 60; i++)
            {
                w.TypeBegin("SkiResortMod.TrailMapTrail");
                for (int p = 0; p < 12; p++) { w.PropertyName("q" + p); w.Write(i + p); }
                for (int a = 0; a < 3; a++)
                {
                    w.PropertyName("a" + a); w.ArrayBegin(400u);
                    for (int k = 0; k < 400; k++) w.Write(k * 7 + i);
                    w.ArrayEnd();
                }
                w.TypeEnd();
            }
            w.ArrayEnd();
            w.PropertyName("lifts"); w.ArrayBegin(8u);
            for (int i = 0; i < 8; i++) { w.TypeBegin("SkiResortMod.TrailMapLift"); for (int p = 0; p < 10; p++) { w.PropertyName("l" + p); w.Write(p * 1.5f); } w.TypeEnd(); }
            w.ArrayEnd();
            w.PropertyName("spots"); w.ArrayBegin(120u);
            for (int i = 0; i < 120; i++) { w.TypeBegin("SkiResortMod.TrailMapSpot"); for (int p = 0; p < 8; p++) { w.PropertyName("s" + p); w.Write(p + i); } w.TypeEnd(); }
            w.ArrayEnd();
            w.TypeEnd();
        }

        private static void CostReport()
        {
            var shapes = new Dictionary<string, ulong>();
            var slot = new HubWriterSlot();
            var sink = new NullWriter();
            Action<IJsonWriter> rows = TrailMapLike;
            for (int i = 0; i < 20; i++) { TrailMapLike(sink); slot.Write(sink, rows, shapes, out _, out _); }   // warm-up
            const int N = 200;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < N; i++) TrailMapLike(sink);
            double direct = sw.Elapsed.TotalMilliseconds / N;
            sw.Restart();
            for (int i = 0; i < N; i++) slot.Write(sink, rows, shapes, out _, out _);
            double guarded = sw.Elapsed.TotalMilliseconds / N;
            var one = new NullWriter(); TrailMapLike(one);
            long gc0 = GC.CollectionCount(0);
            for (int i = 0; i < N; i++) slot.Write(sink, rows, shapes, out _, out _);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "INFO  writer guard cost (synthetic trailMap-like, {0} writer calls per payload): direct {1:F3} ms, guarded {2:F3} ms, +{3:F3} ms per push; gen0 GCs over {4} guarded pushes: {5}",
                one.Calls, direct, guarded, guarded - direct, N, GC.CollectionCount(0) - gc0));
        }

        private static void Row(IJsonWriter w, int id, bool extra)
        {
            w.TypeBegin("Test.Row");
            w.PropertyName("id");
            w.Write(id);
            w.PropertyName("name");
            w.Write("n" + id);
            if (extra)
            {
                w.PropertyName("extra");
                w.Write(true);
            }
            w.TypeEnd();
        }

        private static string Run(HubWriterSlot slot, Dictionary<string, ulong> shapes, Action<IJsonWriter> rows, out bool ok, out string problem)
        {
            var wire = new WireWriter();
            ok = slot.Write(wire, rows, shapes, out problem, out _);
            return wire.Wire.ToString();
        }

        /// <summary>r17 (bridge op trailMap dump): HubWriterBuffer.ToJson renders the recorded payload as the JSON the UI gets.</summary>
        private static void ToJsonTests(Func<bool, string, string, bool> check)
        {
            const string W = "writer guard json";
            var b = new HubWriterBuffer();
            b.TypeBegin("SkiResortMod.TrailMapState");
            b.PropertyName("open"); b.Write(true);
            b.PropertyName("sizeM"); b.Write(1600.5f);
            b.PropertyName("grid"); b.Write(96);
            b.PropertyName("name"); b.Write("Chimney \"Sweep\"\\Run\n");
            b.PropertyName("bad"); b.Write(float.NaN);
            b.PropertyName("none"); b.WriteNull();
            b.PropertyName("big"); b.Write(ulong.MaxValue);
            b.PropertyName("trails"); b.ArrayBegin(2u);
            b.TypeBegin("SkiResortMod.TrailMapTrail"); b.PropertyName("pts"); b.ArrayBegin(3u); b.Write(1); b.Write(-2); b.Write(3u); b.ArrayEnd(); b.TypeEnd();
            b.TypeBegin("SkiResortMod.TrailMapTrail"); b.PropertyName("pts"); b.ArrayBegin(0u); b.ArrayEnd(); b.TypeEnd();
            b.ArrayEnd();
            b.PropertyName("map"); b.MapBegin(2u); b.Write("a"); b.Write(1.25d); b.Write(7); b.Write("x"); b.MapEnd();
            b.PropertyName("empty"); b.TypeBegin("SkiResortMod.Empty"); b.TypeEnd();
            b.TypeEnd();
            string want = "{\"open\":true,\"sizeM\":1600.5,\"grid\":96,\"name\":\"Chimney \\\"Sweep\\\"\\\\Run\\n\",\"bad\":null,\"none\":null," +
                          "\"big\":18446744073709551615,\"trails\":[{\"pts\":[1,-2,3]},{\"pts\":[]}],\"map\":{\"a\":1.25,\"7\":\"x\"},\"empty\":{}}";
            string got = b.ToJson();
            check(got == want, W, "ToJson must render the payload as the UI's JSON: " + got);
            var top = new HubWriterBuffer();
            top.ArrayBegin(2u); top.Write("a"); top.Write(2.5f); top.ArrayEnd();
            check(top.ToJson() == "[\"a\",2.5]", W, "a top-level array: " + top.ToJson());
            var slot = new HubWriterSlot();
            check(slot.GoodJson() == null, W, "a slot that sent nothing has no JSON");
            var shapes = new Dictionary<string, ulong>();
            slot.Write(new NullWriter(), w => { w.ArrayBegin(1u); w.Write(5); w.ArrayEnd(); }, shapes, out _, out _);
            check(slot.GoodJson() == "[5]", W, "the slot's last good payload as JSON: " + slot.GoodJson());
        }

        internal static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "writer guard";
            ToJsonTests(check);
            var shapes = new Dictionary<string, ulong>();
            var slot = new HubWriterSlot();

            // 1. A whole payload goes through unchanged, every token kind.
            Action<IJsonWriter> good = w =>
            {
                w.ArrayBegin(2u);
                Row(w, 1, false);
                Row(w, 2, false);
                w.ArrayEnd();
            };
            string direct;
            {
                var d = new WireWriter();
                good(d);
                direct = d.Wire.ToString();
            }
            string first = Run(slot, shapes, good, out bool ok, out string problem);
            check(ok && problem == null, W, "a whole payload must pass (" + problem + ")");
            check(first == direct, W, "the replay must equal the direct write: " + first + " vs " + direct);

            string kinds;
            {
                Action<IJsonWriter> all = w =>
                {
                    w.TypeBegin("Test.Kinds");
                    w.PropertyName("n"); w.WriteNull();
                    w.PropertyName("b"); w.Write(true);
                    w.PropertyName("i"); w.Write(-5);
                    w.PropertyName("u"); w.Write(7u);
                    w.PropertyName("l"); w.Write(-9000000000L);
                    w.PropertyName("U"); w.Write(18000000000000000000UL);
                    w.PropertyName("f"); w.Write(0.1f);
                    w.PropertyName("d"); w.Write(0.1d);
                    w.PropertyName("s"); w.Write("x");
                    w.PropertyName("m"); w.MapBegin(0u); w.MapEnd();
                    w.TypeEnd();
                };
                var d = new WireWriter();
                all(d);
                kinds = d.Wire.ToString();
                string via = Run(new HubWriterSlot(), new Dictionary<string, ulong>(), all, out bool ok2, out string p2);
                check(ok2 && via == kinds, W, "every token kind must replay exactly: " + via + " vs " + kinds + " " + p2);
            }

            // 2. A throw after TypeBegin: nothing of the cut object reaches the wire; the last good payload goes out.
            Action<IJsonWriter> throwing = w =>
            {
                w.ArrayBegin(2u);
                Row(w, 1, false);
                w.TypeBegin("Test.Row");
                w.PropertyName("id");
                w.Write(2);
                throw new InvalidOperationException("boom");
            };
            string afterThrow = Run(slot, shapes, throwing, out ok, out problem);
            check(!ok && problem != null, W, "a throwing writer must report a problem");
            check(afterThrow == direct, W, "after a throw the last good payload must be replayed, got " + afterThrow);

            // 3. No good payload yet: an empty array, still never a cut object.
            string fresh = Run(new HubWriterSlot(), new Dictionary<string, ulong>(), throwing, out ok, out problem);
            check(!ok && fresh == "A0(a;", W, "a throw with no good payload must send an empty array, got " + fresh);

            // 4. A buffer that is not closed is refused (a missing TypeEnd).
            Action<IJsonWriter> open = w =>
            {
                w.ArrayBegin(1u);
                w.TypeBegin("Test.Row");
                w.PropertyName("id");
                w.Write(1);
                w.ArrayEnd();
            };
            string unbalanced = Run(slot, shapes, open, out ok, out problem);
            check(!ok && unbalanced == direct, W, "an unclosed object must be refused and the last good payload kept, got " + unbalanced);

            // 5. One TypeBegin name with a second property set is refused (the Gameface one-shape rule).
            Action<IJsonWriter> mixed = w =>
            {
                w.ArrayBegin(2u);
                Row(w, 1, false);
                Row(w, 2, true);
                w.ArrayEnd();
            };
            // The first Row shape is already known from step 1: a row with an extra property differs from it.
            string shaped = Run(slot, shapes, mixed, out ok, out problem);
            check(!ok && shaped == direct, W, "a changed property set must be refused, got " + shaped);

            // 6. A refused run must not poison the shape table: the original shape is still accepted afterwards.
            string again = Run(slot, shapes, good, out ok, out problem);
            check(ok && again == direct, W, "the known shape must still pass after refused runs (" + problem + ")");

            // 7. The same property set in another order is the same shape.
            Action<IJsonWriter> reordered = w =>
            {
                w.ArrayBegin(1u);
                w.TypeBegin("Test.Row");
                w.PropertyName("name"); w.Write("z");
                w.PropertyName("id"); w.Write(9);
                w.TypeEnd();
                w.ArrayEnd();
            };
            Run(slot, shapes, reordered, out ok, out problem);
            check(ok, W, "the same property set in another order must pass (" + problem + ")");

            CostReport();

            // 8. A throw never leaves the slot busy: the next call works.
            Run(slot, shapes, throwing, out ok, out problem);
            Run(slot, shapes, good, out ok, out problem);
            check(ok, W, "a slot must recover after a throw (" + problem + ")");
        }
    }
}
