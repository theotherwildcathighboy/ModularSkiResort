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

    internal static class WriterGuardTests
    {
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

        internal static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "writer guard";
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

            // 8. A throw never leaves the slot busy: the next call works.
            Run(slot, shapes, throwing, out ok, out problem);
            Run(slot, shapes, good, out ok, out problem);
            check(ok, W, "a slot must recover after a throw (" + problem + ")");
        }
    }
}
