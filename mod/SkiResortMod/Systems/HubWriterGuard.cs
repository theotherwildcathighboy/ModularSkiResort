// HubWriterGuard - a raw hub binding writer never leaves a cut object in the payload (R15 robust, item 1).
//
// Why: Gameface exits silently (no log, no dump) when one TypeBegin name arrives with two different property sets. A writer that
// throws after its TypeBegin used to leave exactly that: a cut object. The guard lets the writer fill a BUFFER, not the real writer.
// Only a buffer that is whole (balanced, every object complete, every type name with the property set it had before) is replayed
// into the real writer. Otherwise the previous good payload of that binding is replayed (stale, but of the right shape), or an empty
// array when there is none yet. Nothing the failed run wrote ever reaches Gameface.
//
// Pure on purpose (only IJsonWriter): tests/BindingBatch links this file and stubs the interface, so the rules run headless.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    /// <summary>Records the IJsonWriter calls of one payload, tracks the nesting, and replays them into the real writer.</summary>
    internal sealed class HubWriterBuffer : IJsonWriter
    {
        private enum Op : byte { TypeBegin, TypeEnd, MapBegin, MapEnd, ArrayBegin, ArrayEnd, Prop, Null, Bool, Int, UInt, Long, ULong, Float, Double, Str }

        private struct Rec
        {
            public Op Kind;
            public string Text;
            public long Num;
            public double Real;
        }

        private struct Frame
        {
            public char Kind;          // 't' type, 'a' array, 'm' map
            public string Type;
            public ulong Sum;          // order-insensitive sum of the property name hashes
            public int Props;
        }

        private struct Done
        {
            public string Type;
            public ulong Shape;
        }

        private readonly List<Rec> m_Recs = new List<Rec>(256);
        private readonly List<Frame> m_Stack = new List<Frame>(16);
        private readonly List<Done> m_Done = new List<Done>(64);
        private string m_Corrupt;

        public string debugName => "HubWriterBuffer";

        public int Count => m_Recs.Count;

        public void Clear()
        {
            m_Recs.Clear();
            m_Stack.Clear();
            m_Done.Clear();
            m_Corrupt = null;
        }

        private void Add(Op op, string text = null, long num = 0, double real = 0d)
        {
            m_Recs.Add(new Rec { Kind = op, Text = text, Num = num, Real = real });
        }

        private void Push(char kind, string type)
        {
            m_Stack.Add(new Frame { Kind = kind, Type = type });
        }

        private void Pop(char kind)
        {
            if (m_Stack.Count == 0 || m_Stack[m_Stack.Count - 1].Kind != kind)
            {
                m_Corrupt = m_Corrupt ?? "unbalanced end token '" + kind + "'";
                return;
            }
            Frame f = m_Stack[m_Stack.Count - 1];
            m_Stack.RemoveAt(m_Stack.Count - 1);
            if (kind == 't')
                m_Done.Add(new Done { Type = f.Type, Shape = f.Sum * 31UL + (ulong)f.Props });
        }

        private static ulong HashName(string name)
        {
            ulong h = 1469598103934665603UL;   // FNV-1a over the chars
            for (int i = 0; i < name.Length; i++)
                h = (h ^ name[i]) * 1099511628211UL;
            return h;
        }

        public void TypeBegin(string name) { Add(Op.TypeBegin, name); Push('t', name); }
        public void TypeEnd() { Add(Op.TypeEnd); Pop('t'); }
        public void MapBegin(uint size) { Add(Op.MapBegin, null, size); Push('m', null); }
        public void MapEnd() { Add(Op.MapEnd); Pop('m'); }
        public void ArrayBegin(uint size) { Add(Op.ArrayBegin, null, size); Push('a', null); }
        public void ArrayEnd() { Add(Op.ArrayEnd); Pop('a'); }

        public void PropertyName(string name)
        {
            Add(Op.Prop, name);
            if (m_Stack.Count > 0 && m_Stack[m_Stack.Count - 1].Kind == 't')
            {
                Frame f = m_Stack[m_Stack.Count - 1];
                f.Sum += HashName(name ?? "");
                f.Props++;
                m_Stack[m_Stack.Count - 1] = f;
            }
        }

        public void WriteNull() => Add(Op.Null);
        public void Write(bool value) => Add(Op.Bool, null, value ? 1 : 0);
        public void Write(int value) => Add(Op.Int, null, value);
        public void Write(uint value) => Add(Op.UInt, null, value);
        public void Write(long value) => Add(Op.Long, null, value);
        public void Write(ulong value) => Add(Op.ULong, null, unchecked((long)value));
        public void Write(float value) => Add(Op.Float, null, 0, value);
        public void Write(double value) => Add(Op.Double, null, 0, value);
        public void Write(string value) => Add(Op.Str, value);

        /// <summary>Null when the buffer is whole: balanced, and every finished object has the property set its type name had
        /// before (checked against and then added to <paramref name="shapes"/>). Otherwise what is wrong. A type name that is new is
        /// accepted and recorded only when the whole buffer is fine.</summary>
        public string Validate(Dictionary<string, ulong> shapes)
        {
            if (m_Corrupt != null)
                return m_Corrupt;
            if (m_Stack.Count != 0)
                return "cut object: " + m_Stack.Count + " token(s) still open (innermost " + Describe(m_Stack[m_Stack.Count - 1]) + ")";
            for (int i = 0; i < m_Done.Count; i++)
            {
                Done d = m_Done[i];
                if (d.Type != null && shapes.TryGetValue(d.Type, out ulong seen) && seen != d.Shape)
                    return "type '" + d.Type + "' has a different property set than before";
            }
            for (int i = 0; i < m_Done.Count; i++)
            {
                if (m_Done[i].Type != null)
                    shapes[m_Done[i].Type] = m_Done[i].Shape;
            }
            return null;
        }

        private static string Describe(Frame f)
        {
            return f.Kind == 't' ? "object '" + f.Type + "'" : f.Kind == 'a' ? "array" : "map";
        }

        public void Replay(IJsonWriter to)
        {
            List<Rec> r = m_Recs;
            for (int i = 0; i < r.Count; i++)
            {
                Rec x = r[i];
                switch (x.Kind)
                {
                    case Op.TypeBegin: to.TypeBegin(x.Text); break;
                    case Op.TypeEnd: to.TypeEnd(); break;
                    case Op.MapBegin: to.MapBegin((uint)x.Num); break;
                    case Op.MapEnd: to.MapEnd(); break;
                    case Op.ArrayBegin: to.ArrayBegin((uint)x.Num); break;
                    case Op.ArrayEnd: to.ArrayEnd(); break;
                    case Op.Prop: to.PropertyName(x.Text); break;
                    case Op.Null: to.WriteNull(); break;
                    case Op.Bool: to.Write(x.Num != 0); break;
                    case Op.Int: to.Write((int)x.Num); break;
                    case Op.UInt: to.Write((uint)x.Num); break;
                    case Op.Long: to.Write(x.Num); break;
                    case Op.ULong: to.Write(unchecked((ulong)x.Num)); break;
                    case Op.Float: to.Write((float)x.Real); break;
                    case Op.Double: to.Write(x.Real); break;
                    case Op.Str: to.Write(x.Text); break;
                }
            }
        }
    }

    /// <summary>One raw binding: its working buffer and its last good payload.</summary>
    internal sealed class HubWriterSlot
    {
        private HubWriterBuffer m_Work = new HubWriterBuffer();
        private HubWriterBuffer m_Good = new HubWriterBuffer();
        private bool m_HasGood;
        private bool m_Busy;

        public bool HasGood => m_HasGood;

        /// <summary>What the last Write sent: "fresh", "last-good" or "empty". Writes counts the calls (the fault op reads both).</summary>
        public string LastOutcome { get; private set; } = "none";
        public int LastOps { get; private set; }
        public int Writes { get; private set; }

        /// <summary>Test seam (the bridge op hubWriterFault): the next Write fills its rows, then starts an object and throws, so the
        /// buffer holds a cut object exactly as a writer exception would leave it. Cleared by that Write.</summary>
        public bool FaultNext { get; set; }

        /// <summary>Runs <paramref name="rows"/> into the buffer and replays a whole payload into <paramref name="real"/>. On any
        /// failure (a throw, a cut object, a changed property set) the last good payload goes out instead, or an empty array when
        /// none exists. Returns true when the fresh payload went out; <paramref name="problem"/> says what failed otherwise.</summary>
        public bool Write(IJsonWriter real, Action<IJsonWriter> rows, Dictionary<string, ulong> shapes, out string problem,
            out Exception error)
        {
            problem = null;
            error = null;
            Writes++;
            if (m_Busy)
            {
                rows(real);   // a writer that reaches itself again: no second buffer, the caller owns the outcome
                return true;
            }
            m_Busy = true;
            try
            {
                m_Work.Clear();
                try
                {
                    rows(m_Work);
                    if (FaultNext)
                    {
                        FaultNext = false;
                        m_Work.TypeBegin("HubWriterGuard.FaultProbe");   // never replayed (the throw below); outside the SkiResortMod. names, so contract rule R2 does not ask for a TS interface
                        m_Work.PropertyName("cut");
                        throw new InvalidOperationException("hubWriterFault: forced writer exception");
                    }
                }
                catch (Exception e)
                {
                    error = e;
                    problem = "the writer threw " + e.GetType().Name;
                }
                if (problem == null)
                    problem = m_Work.Validate(shapes);
                if (problem == null)
                {
                    HubWriterBuffer t = m_Good;
                    m_Good = m_Work;
                    m_Work = t;
                    m_HasGood = true;
                    m_Good.Replay(real);
                    LastOutcome = "fresh";
                    LastOps = m_Good.Count;
                    return true;
                }
                if (m_HasGood)
                {
                    m_Good.Replay(real);
                    LastOutcome = "last-good";
                    LastOps = m_Good.Count;
                }
                else
                {
                    real.ArrayBegin(0u);
                    real.ArrayEnd();
                    LastOutcome = "empty";
                    LastOps = 2;
                }
                return false;
            }
            finally
            {
                m_Busy = false;
            }
        }
    }
}
