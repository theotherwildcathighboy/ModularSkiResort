// The player's changes to the areas of the trail map, two buffers on the Welcome Sign: SkiMapArea (one row per area: name, view, on the poster)
// and SkiMapLift (one row per lift: the areas of its two ends). No buffer = the automatic areas. Rules: PanoramaAreaEdits.
// Both layouts (v1, 81 and 37 bytes) are a save-format contract (SaveLayouts): a released layout never changes, new fields go in a new type.
// SPARE RULE: a later build gives m_Spare or a free m_Flags bit a meaning WITHOUT a version bump, so MapAreaRows.Write starts from the row there
// is and changes only its own fields. Never rename a type or move its namespace without [FormerlySerializedAs].
// Gate: SaveBatch SL-MA.

using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiMapArea, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiMapArea : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags bit 0: no picture on the poster. Bit 1: m_View is the player's.</summary>
        public const int FlagPictureOff = 1 << 0, FlagView = 1 << 1;

        /// <summary>1 and up, unique on the sign. SkiMapLift names areas by it.</summary>
        public int m_Id;

        /// <summary>FlagPictureOff, FlagView. Other bits reserved: keep as read.</summary>
        public int m_Flags;

        /// <summary>The view's direction, a step of PanoramaAreaEdits.Views (15 degrees). Read only with FlagView.</summary>
        public int m_View;

        /// <summary>The name, 64 bytes of UTF-8, zero filled, the first byte lowest. All zero = the automatic name.</summary>
        public long m_N0, m_N1, m_N2, m_N3, m_N4, m_N5, m_N6, m_N7;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>The name, or null for the automatic one. Bytes that are no UTF-8 come back as the replacement character.</summary>
        public string Name
        {
            get
            {
                long[] n = { m_N0, m_N1, m_N2, m_N3, m_N4, m_N5, m_N6, m_N7 };
                var b = new byte[PanoramaAreaEdits.NameBytes];
                int len = 0;
                for (int i = 0; i < b.Length; i++)
                {
                    b[i] = (byte)(n[i >> 3] >> ((i & 7) * 8));
                    if (b[i] == 0)
                        break;
                    len++;
                }
                return len == 0 ? null : Encoding.UTF8.GetString(b, 0, len);
            }
        }

        /// <summary>This row with an area's values; the other flag bits, the spare and the version as read.</summary>
        public SkiMapArea With(PanoramaAreaEdits.AreaRow a)
        {
            SkiMapArea v = this;
            v.m_Id = a.Id;
            v.m_Flags = (m_Flags & ~(FlagPictureOff | FlagView)) | (a.PictureOff ? FlagPictureOff : 0) | (a.View >= 0 ? FlagView : 0);
            v.m_View = math.max(0, a.View);
            byte[] b = Encoding.UTF8.GetBytes(PanoramaAreaEdits.Fit(a.Name ?? ""));
            var n = new long[8];
            for (int i = 0; i < b.Length; i++)
                n[i >> 3] |= (long)b[i] << ((i & 7) * 8);
            v.m_N0 = n[0]; v.m_N1 = n[1]; v.m_N2 = n[2]; v.m_N3 = n[3]; v.m_N4 = n[4]; v.m_N5 = n[5]; v.m_N6 = n[6]; v.m_N7 = n[7];
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Id);
            writer.Write(m_Flags);
            writer.Write(m_View);
            writer.Write(m_N0);
            writer.Write(m_N1);
            writer.Write(m_N2);
            writer.Write(m_N3);
            writer.Write(m_N4);
            writer.Write(m_N5);
            writer.Write(m_N6);
            writer.Write(m_N7);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Id);
            reader.Read(out m_Flags);
            reader.Read(out m_View);
            reader.Read(out m_N0);
            reader.Read(out m_N1);
            reader.Read(out m_N2);
            reader.Read(out m_N3);
            reader.Read(out m_N4);
            reader.Read(out m_N5);
            reader.Read(out m_N6);
            reader.Read(out m_N7);
            reader.Read(out m_Spare);
        }
    }

    // Stripped saved AQN as a literal. Rules in SkiRunBinding.cs "SELF-ALIAS"
    [FormerlySerializedAs("SkiResortMod.Systems.SkiMapLift, SkiResortMod")]
    [InternalBufferCapacity(0)]
    public struct SkiMapLift : IBufferElementData, ISerializable
    {
        /// <summary>Layout version written by this build.</summary>
        public const byte CurrentVersion = 1;

        /// <summary>m_Flags bit 0: the lift is gone, the row waits for one built in the same place.</summary>
        public const int FlagGone = 1 << 0;

        /// <summary>The lift's bottom station. Null: it was gone at save time.</summary>
        public Entity m_Lift;

        /// <summary>SkiMapArea.m_Id of the bottom and the top station's area.</summary>
        public int m_BaseArea, m_TopArea;

        /// <summary>Where the stations stood (plan, cm).</summary>
        public int m_BaseX, m_BaseZ, m_TopX, m_TopZ;

        /// <summary>FlagGone. Other bits reserved: keep as read.</summary>
        public int m_Flags;

        /// <summary>Reserved, 0. Keep as read.</summary>
        public int m_Spare;

        /// <summary>Layout version this row was created with or loaded from (not written: Serialize writes CurrentVersion).</summary>
        public byte m_Version;

        /// <summary>This row with a lift's values; the other flag bits, the spare and the version as read.</summary>
        public SkiMapLift With(in PanoramaAreaEdits.LiftRow r)
        {
            SkiMapLift v = this;
            v.m_Lift = MapAreaRows.EntityOf(r.Lift);
            v.m_BaseArea = r.BaseArea;
            v.m_TopArea = r.TopArea;
            v.m_BaseX = MapAreaRows.Cm(r.Base.x);
            v.m_BaseZ = MapAreaRows.Cm(r.Base.y);
            v.m_TopX = MapAreaRows.Cm(r.Top.x);
            v.m_TopZ = MapAreaRows.Cm(r.Top.y);
            v.m_Flags = r.Gone ? m_Flags | FlagGone : m_Flags & ~FlagGone;
            return v;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Typed locals pin the IWriter.Write(byte) overload
            byte version = CurrentVersion;
            writer.Write(version);
            writer.Write(m_Lift);     // remapped on load (Owner.cs:17)
            writer.Write(m_BaseArea);
            writer.Write(m_TopArea);
            writer.Write(m_BaseX);
            writer.Write(m_BaseZ);
            writer.Write(m_TopX);
            writer.Write(m_TopZ);
            writer.Write(m_Flags);
            writer.Write(m_Spare);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out m_Version);
            reader.Read(out m_Lift);  // -1 / out of range -> Entity.Null (Owner.cs:22)
            reader.Read(out m_BaseArea);
            reader.Read(out m_TopArea);
            reader.Read(out m_BaseX);
            reader.Read(out m_BaseZ);
            reader.Read(out m_TopX);
            reader.Read(out m_TopZ);
            reader.Read(out m_Flags);
            reader.Read(out m_Spare);
        }
    }

    /// <summary>The saved rows as PanoramaAreaEdits and back.</summary>
    public static class MapAreaRows
    {
        /// <summary>An entity as a key; 0 for Entity.Null (no live entity has version 0).</summary>
        public static long KeyOf(Entity e) => ((long)e.Version << 32) | (uint)e.Index;

        public static Entity EntityOf(long key) => new Entity { Index = (int)(uint)key, Version = (int)(key >> 32) };

        internal static int Cm(float m) => (int)math.round(m * 100f);

        /// <summary>The edits the rows hold. Rows that name no known area (a damaged save) are left out; without an area there are no edits.</summary>
        public static PanoramaAreaEdits Read(IReadOnlyList<SkiMapArea> areas, IReadOnlyList<SkiMapLift> lifts)
        {
            var e = new PanoramaAreaEdits();
            foreach (SkiMapArea a in areas)
                if (a.m_Id > 0 && !e.Areas.Exists(x => x.Id == a.m_Id))
                    e.Areas.Add(new PanoramaAreaEdits.AreaRow { Id = a.m_Id, Name = a.Name, PictureOff = (a.m_Flags & SkiMapArea.FlagPictureOff) != 0,
                        View = (a.m_Flags & SkiMapArea.FlagView) != 0 ? math.clamp(a.m_View, 0, PanoramaAreaEdits.Views - 1) : -1 });
            foreach (SkiMapLift l in lifts)
                if (e.Areas.Exists(x => x.Id == l.m_BaseArea) && e.Areas.Exists(x => x.Id == l.m_TopArea))
                    e.Lifts.Add(new PanoramaAreaEdits.LiftRow { Lift = KeyOf(l.m_Lift), Base = 0.01f * new float2(l.m_BaseX, l.m_BaseZ), Top = 0.01f * new float2(l.m_TopX, l.m_TopZ),
                        BaseArea = l.m_BaseArea, TopArea = l.m_TopArea, Gone = (l.m_Flags & SkiMapLift.FlagGone) != 0 || l.m_Lift.Equals(Entity.Null) });
            return e;
        }

        /// <summary>The rows of the edits. A row that was there keeps its spare fields: an area by its id, a lift by its station.</summary>
        public static void Write(PanoramaAreaEdits e, IReadOnlyList<SkiMapArea> wasAreas, IReadOnlyList<SkiMapLift> wasLifts, List<SkiMapArea> areas, List<SkiMapLift> lifts)
        {
            areas.Clear();
            lifts.Clear();
            foreach (PanoramaAreaEdits.AreaRow a in e.Areas)
            {
                var row = new SkiMapArea { m_Version = SkiMapArea.CurrentVersion };
                foreach (SkiMapArea w in wasAreas)
                    if (w.m_Id == a.Id)
                        row = w;
                areas.Add(row.With(a));
            }
            foreach (PanoramaAreaEdits.LiftRow l in e.Lifts)
            {
                var row = new SkiMapLift { m_Version = SkiMapLift.CurrentVersion };
                foreach (SkiMapLift w in wasLifts)
                    if (l.Lift != 0 && KeyOf(w.m_Lift) == l.Lift)
                        row = w;
                lifts.Add(row.With(l));
            }
        }
    }
}
