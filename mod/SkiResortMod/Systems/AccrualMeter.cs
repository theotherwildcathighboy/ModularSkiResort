// The accrual meter of a monthly charge debited from PlayerMoney (the lift running charge, the run upkeep, the coach bill): the pass
// gate on elapsed sim frames, the fractional carry, the idle state, the rate of the last pass and the [charge] / [idle] log decisions.
// Per load, never saved: the first tick after a load anchors the meter, so nothing is owed for the time before the load and the carry
// (< 1 credit) starts at 0. The pure part has no Unity or Entities types (tests/ResortBatch links this file: AccrualMeterTests
// holds the golden); the game part below writes the lines and debits the City's PlayerMoney.

using System;
using Unity.Mathematics;
#if !NETCOREAPP
using Game.City;
using Unity.Burst;
using Unity.Entities;
using Unity.Jobs;
#endif

namespace SkiResortMod.Systems
{
    internal sealed partial class AccrualMeter
    {
        public const string IdleNotArmed = "not armed (not in a city)";
        public const string IdleFirstPass = "first charge pass pending";
        public const string IdleDisabled = "disabled after an exception (see the !!! line)";
        public const string IdleNoMoney = "the City entity has no PlayerMoney (charges accrue but are not billed)";
        public const string IdleNotFinite = "the monthly rate is not a finite number";

        /// <summary>The pass cadence in elapsed sim frames. The elapsed-frame accrual keeps the amount exact at any cadence.</summary>
        public const int DefaultIntervalFrames = 1024;
        /// <summary>Heartbeat: a charge line every Nth billed pass even at an unchanged rate (~8 lines per game day at 1024).</summary>
        public const int DefaultLogEveryNth = 32;
        /// <summary>At most one charge line per this many wall-clock seconds; the rest of a burst folds into one summary.</summary>
        public const float LogWindowS = 10f;

        internal enum Step : byte
        {
            /// <summary>Between passes.</summary>
            Wait,
            /// <summary>The first tick of a load: the meter starts here and bills nothing.</summary>
            Anchor,
            /// <summary>A charge pass is due over the elapsed frames.</summary>
            Pass,
        }

        /// <summary>The log tag: "Lifts" writes "Lifts [charge]" and "Lifts [idle]".</summary>
        public readonly string Tag;
        public readonly int IntervalFrames;
        public readonly int LogEveryNth;

        private bool m_Armed, m_FrameValid, m_NoMoneyWarned;
        private uint m_LastFrame;
        private float m_Carry;
        private long m_Passes;
        private int m_LastLoggedRate = -1;
        private string m_LastIdleReason;

        public AccrualMeter(string tag, int intervalFrames = DefaultIntervalFrames, int logEveryNth = DefaultLogEveryNth)
        {
            Tag = tag;
            IntervalFrames = intervalFrames;
            LogEveryNth = logEveryNth;
        }

        /// <summary>Game mode loaded: the meter waits for its anchor tick. Off in the Editor and the menu.</summary>
        public bool Armed => m_Armed;

        /// <summary>The monthly rate of the last billable pass. 0 while idle or disabled and before the first pass of a load.</summary>
        public float LastMonthlyRate { get; private set; }

        /// <summary>"" while billing. Otherwise why nothing is billed.</summary>
        public string IdleReason { get; private set; } = IdleNotArmed;

        /// <summary>The credits debited from the City since this load.</summary>
        public long DebitedThisLoad { get; private set; }

        /// <summary>Accrued credits not debited yet: under 1, except while the City has no PlayerMoney.</summary>
        public float Carry => m_Carry;

        /// <summary>Billed passes this load.</summary>
        public long Passes => m_Passes;

        /// <summary>A load completed (<paramref name="game"/>: Game mode). Forgets everything; the next tick anchors.</summary>
        public void Load(bool game)
        {
            m_Armed = game;
            m_FrameValid = false;
            m_NoMoneyWarned = false;
            m_LastFrame = 0;
            m_Carry = 0f;
            m_Passes = 0;
            m_LastLoggedRate = -1;
            m_LastIdleReason = null;
            LastMonthlyRate = 0f;
            DebitedThisLoad = 0;
            IdleReason = game ? IdleFirstPass : IdleNotArmed;
            OnLoad();
        }

        partial void OnLoad();

        /// <summary>One tick at <paramref name="frame"/>. <paramref name="elapsed"/> = frames since the last pass (wrap-safe), set for
        /// Pass only.</summary>
        public Step Advance(uint frame, out uint elapsed)
        {
            elapsed = 0;
            if (!m_FrameValid)
            {
                m_FrameValid = true;
                m_LastFrame = frame;
                return Step.Anchor;
            }
            uint since = frame - m_LastFrame;
            if (since < (uint)IntervalFrames)
                return Step.Wait;
            m_LastFrame = frame;
            elapsed = since;
            return Step.Pass;
        }

        /// <summary>Null when <paramref name="monthlyRate"/> bills. Else the idle reason: <paramref name="zeroReason"/> for 0 or less,
        /// IdleNotFinite for NaN or infinity (such a rate would poison the carry for the rest of the load).</summary>
        public static string IdleFor(float monthlyRate, string zeroReason)
        {
            if (float.IsNaN(monthlyRate) || float.IsInfinity(monthlyRate))
                return IdleNotFinite;
            return monthlyRate > 0f ? null : zeroReason;
        }

        /// <summary>Nothing bills this pass. True on a reason transition: the caller writes the [idle] line once (silence and spam both
        /// impossible) and the next billed pass logs unconditionally.</summary>
        public bool Idle(string reason)
        {
            LastMonthlyRate = 0f;
            IdleReason = reason;
            if (m_LastIdleReason == reason)
                return false;
            m_LastIdleReason = reason;
            m_LastLoggedRate = -1;
            return true;
        }

        /// <summary>carry += rate x elapsed / month (SkiMoneyRules.Accrue). Returns the whole credits due; the carry keeps the fraction.
        /// The caller checked the rate with IdleFor.</summary>
        public int Accrue(float monthlyRate, uint elapsedFrames, int daysPerYear)
        {
            LastMonthlyRate = monthlyRate;
            return SkiMoneyRules.Accrue(ref m_Carry, monthlyRate, elapsedFrames, daysPerYear);
        }

        /// <summary>The City could not pay <paramref name="debit"/>: it goes back into the carry, nothing is lost. True the first time
        /// this load (the caller warns once).</summary>
        public bool Unpaid(int debit)
        {
            m_Carry += debit;
            IdleReason = IdleNoMoney;
            if (m_NoMoneyWarned)
                return false;
            m_NoMoneyWarned = true;
            return true;
        }

        public void Paid(int debit)
        {
            DebitedThisLoad += debit;
        }

        /// <summary>The pass billed (paid, or nothing whole due yet). True when a charge line is due: the rounded rate changed, or the
        /// heartbeat. <paramref name="force"/>: the first line after a load or an idle spell, never folded away.</summary>
        public bool Billed(float monthlyRate, out int rateBucket, out bool force)
        {
            m_Passes++;
            m_LastIdleReason = null;
            IdleReason = "";
            rateBucket = (int)math.round(monthlyRate);
            force = false;
            if (rateBucket == m_LastLoggedRate && m_Passes % LogEveryNth != 1)
                return false;
            force = m_LastLoggedRate < 0;
            m_LastLoggedRate = rateBucket;
            return true;
        }

        /// <summary>The owner system threw: it bills nothing until the next load.</summary>
        public void Disable()
        {
            LastMonthlyRate = 0f;
            IdleReason = IdleDisabled;
        }
    }

#if !NETCOREAPP
    internal sealed partial class AccrualMeter
    {
        private FoldedLog m_ChargeLog;
        private ErrorLatch m_Error;

        private FoldedLog ChargeLog => m_ChargeLog ??= new FoldedLog(Tag + " [charge] ", "charge line(s)", LogWindowS,
            w => $"debit {w.Range(0, "F0")} per pass, rate {w.Range(1, "F0")}/month");

        partial void OnLoad() => ChargeLog.Reset();   // the owner flushed it in OnGamePreload: nothing carries over

        /// <summary>True when <paramref name="monthlyRate"/> bills; else the meter goes idle (IdleFor) and logs a transition.</summary>
        public bool Begin(float monthlyRate, string zeroReason)
        {
            string why = IdleFor(monthlyRate, zeroReason);
            if (why == null)
                return true;
            SetIdle(why);
            return false;
        }

        /// <summary>The owner system threw: Disable, and its "!!!" line once per load.</summary>
        public void Fail(string tag, string consequence, Exception e)
        {
            Disable();
            m_Error.Fail(tag, consequence, e);
        }

        public void SetIdle(string reason)
        {
            if (!Idle(reason))
                return;
            ChargeLog.Flush();   // the folded passes before the idle spell come first, so the log reads in order
            Mod.Log.Info($"{Tag} [idle]: {reason} — nothing billed; re-evaluated every {IntervalFrames} sim frames");
        }

        /// <summary>Subtracts <paramref name="debit"/> from the City's PlayerMoney in a Burst job on <paramref name="dependency"/> (on the
        /// main thread GetComponentData / SetComponentData would complete every vanilla job that reads or writes the city's money). The caller
        /// assigns <paramref name="handle"/> to its Dependency and passes a lookup it updated this frame. False when the City has none: the debit
        /// stays in the carry and the pass ends unbilled.</summary>
        public bool Debit(EntityManager em, Entity city, int debit, ComponentLookup<PlayerMoney> money, JobHandle dependency, out JobHandle handle)
        {
            handle = dependency;
            if (debit <= 0)
                return true;
            if (city == Entity.Null || !em.HasComponent<PlayerMoney>(city))
            {
                if (Unpaid(debit))
                    Mod.Log.Warn($"{Tag} [charge]: City entity has no PlayerMoney — charges accrue but cannot be billed (warned once per load)");
                return false;
            }
            if (GameLayoutGuardSystem.BurstOk(nameof(AccrualDebitBurst)))
            {
                handle = new AccrualDebitBurst.DebitJob { CityEntity = city, Amount = debit, Money = money }.Schedule(dependency);
            }
            else
            {
                // A game patch resized PlayerMoney or City since this build: the main-thread write (it waits for the money's jobs)
                PlayerMoney m = em.GetComponentData<PlayerMoney>(city);
                m.Subtract(debit);
                em.SetComponentData(city, m);
            }
            Paid(debit);
            return true;
        }

        /// <summary>The City's balance for a charge line ("n/a" without PlayerMoney), through the caller's lookup without a wait: a log value.
        /// The debit job of this pass has usually not run yet, so the line says "balance before this debit". An unsynchronized read: no
        /// problem in the shipped player, which has no job safety checks.</summary>
        public static string Balance(ComponentLookup<PlayerMoney> money, Entity city)
        {
            return city != Entity.Null && money.TryGetComponent(city, out PlayerMoney m) ? m.money.ToString() : "n/a";
        }

        /// <summary>A charge line Billed asked for: plain, folded, or the summary of a burst.</summary>
        public void Offer(string body, bool force, int debit, int rateBucket)
        {
            ChargeLog.Offer(body, force, debit, rateBucket);
        }

        /// <summary>The summary of a burst whose window has passed. Every tick: one int compare while nothing is folded.</summary>
        public void Tick()
        {
            ChargeLog.Tick();
        }

        /// <summary>Everything folded, now (OnGamePreload, OnDestroy).</summary>
        public void Flush()
        {
            ChargeLog.Flush();
        }
    }

    /// <summary>The Burst debit of AccrualMeter.Debit, in a class of its own (not a system): when a game patch resizes a struct it holds
    /// (GameLayoutGuardSystem.BurstOk is false), the debit runs on the main thread instead, so the charges never stop.</summary>
    internal static class AccrualDebitBurst
    {
        [BurstCompile]
        internal struct DebitJob : IJob
        {
            public Entity CityEntity;   // not "City": the lock tool would read the name as Game.City.City
            public int Amount;
            public ComponentLookup<PlayerMoney> Money;

            public void Execute()
            {
                if (!Money.TryGetComponent(CityEntity, out PlayerMoney m))
                    return;
                m.Subtract(Amount);   // PlayerMoney.Subtract clamps
                Money[CityEntity] = m;
            }
        }
    }
#endif
}
