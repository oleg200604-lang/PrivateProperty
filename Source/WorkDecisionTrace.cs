using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Per-game, nonpersistent fail-open (to vanilla AI, not to property permissions).
    // An exception in one optional job source cannot prevent the normal job search.
    public sealed class WorkDecisionTrace : GameComponent
    {
        private sealed class Stage
        {
            internal readonly JobRetryGate gate = new JobRetryGate();
            internal string issue;
            internal int issueTick = -1;
        }
        private sealed class Entry
        {
            internal readonly Dictionary<string, Stage> stages = new Dictionary<string, Stage>();
            internal string lastJob, lastStage;
            internal int lastIssued = -1, lastVanilla = -1;
        }
        private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        public WorkDecisionTrace(Game game) { }
        private static WorkDecisionTrace Instance => Current.Game?.GetComponent<WorkDecisionTrace>();

        private Entry For(Pawn pawn) => ReadMemo.Get(entries, pawn.thingIDNumber, () => new Entry());
        private static string TargetKey(LocalTargetInfo t)
        {
            if (!t.IsValid) return "-";
            Thing thing = t.Thing;
            return thing == null ? t.Cell.ToString() : thing.thingIDNumber + "/" + thing.stackCount;
        }
        private static string JobKey(Job job) => job?.def == null ? "-" :
            job.def.defName + ":" + TargetKey(job.targetA) + ":" + TargetKey(job.targetB);
        private static string Signature(Pawn pawn, Job job)
        {
            Thing held = pawn.carryTracker?.CarriedThing;
            return JobKey(job) + ":" + pawn.Position + ":" + (held == null ? "-" : held.thingIDNumber + "/" + held.stackCount);
        }
        internal static Job Try(Pawn pawn, string source, Func<Job> choose)
        {
            if (pawn == null) return null;
            var trace = Instance;
            var entry = trace?.For(pawn);
            var stage = entry == null ? null : ReadMemo.Get(entry.stages, source, () => new Stage());
            int now = Find.TickManager.TicksGame;
            if (stage != null && !stage.gate.CanTry(now)) return null;
            try
            {
                Job job = choose();
                if (job?.def == null) return null;
                if (stage != null)
                {
                    int since = JobKey(job) == JobKey(pawn.CurJob) ? pawn.CurJob.startTick : -1;
                    if (!stage.gate.Allow(Signature(pawn, job), now, since))
                    {
                        stage.issue = "PP_WorkRetryLoop".Translate(job.def.defName).ToString();
                        stage.issueTick = now;
                        return null;
                    }
                    entry.lastJob = JobKey(job);
                    entry.lastStage = source;
                    entry.lastIssued = now;
                }
                return job;
            }
            catch (Exception e)
            {
                if (stage != null)
                {
                    stage.gate.Fail(now);
                    stage.issue = e.GetBaseException().Message;
                    stage.issueTick = now;
                }
                // The gate also bounds log frequency per pawn/source.
                Log.Warning("[PrivateProperty] Optional work source " + source + " for " + pawn.LabelShort + " failed; vanilla fallback: " + e);
                return null;
            }
        }
        internal static void Vanilla(Pawn pawn)
        {
            if (pawn != null && Instance != null) Instance.For(pawn).lastVanilla = Find.TickManager.TicksGame;
        }
        internal static IEnumerable<string> Describe(Pawn pawn)
        {
            Job job = pawn.CurJob;
            int now = Find.TickManager.TicksGame;
            string carried = pawn.carryTracker?.CarriedThing?.LabelCap.ToString() ?? "—";
            string food = pawn.needs?.food == null ? "—" : (pawn.needs.food.CurLevelPercentage * 100f).ToString("0");
            string rest = pawn.needs?.rest == null ? "—" : (pawn.needs.rest.CurLevelPercentage * 100f).ToString("0");
            yield return "PP_DiagnosticsPawnWork".Translate(pawn.LabelShort, JobKey(job),
                job == null ? 0 : Math.Max(0, now - job.startTick), pawn.Position, carried, food, rest);
            if (Instance == null || !Instance.entries.TryGetValue(pawn.thingIDNumber, out Entry entry)) yield break;
            if (entry.lastIssued >= 0 || entry.lastVanilla >= 0)
                yield return "PP_DiagnosticsPawnSearch".Translate(entry.lastStage ?? "—", entry.lastJob ?? "—",
                    entry.lastIssued, entry.lastVanilla);
            foreach (var pair in entry.stages.Where(x => x.Value.issueTick >= 0))
                yield return "PP_DiagnosticsPawnWorkIssue".Translate(pair.Key, pair.Value.issue,
                    pair.Value.issueTick, Math.Max(0, pair.Value.gate.BlockedUntil - now));
        }
    }
}
