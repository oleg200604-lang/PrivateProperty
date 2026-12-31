using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public enum PrivateZoneType { Residence, Public, Shop, Workshop, Service }

    [StaticConstructorOnStartup]
    public static class PPTextures
    {
        public static readonly Texture2D Type =
            ContentFinder<Texture2D>.Get("UI/Designators/ZoneCreate_Stockpile", false) ?? BaseContent.BadTex;
        public static readonly Texture2D Owner =
            ContentFinder<Texture2D>.Get("UI/Commands/AssignOwner", false) ?? BaseContent.BadTex;
    }

    /// <summary>Тимчасовий дозвіл запрошеному колоністу.</summary>
    public class GuestPass : IExposable
    {
        public Pawn pawn;
        public int expireTick;

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref expireTick, "expireTick");
        }
    }

    /// <summary>
    /// Приватна власність: власний набір клітинок (стіни, двері й меблі входять),
    /// який НЕ є ванільною зоною і тому не втрачає клітинки під будівлями.
    /// </summary>
    public class PropertyArea : IExposable
    {
        public static readonly Color DefaultColor = new Color(0.62f, 0.50f, 0.78f, 0.09f);
        public static PropertyArea Highlighted; // підсвічується, поки відкрите вікно керування

        public Map map;
        public int id;
        public string label;
        public PrivateZoneType type = PrivateZoneType.Residence;
        public Color color = DefaultColor;
        public List<IntVec3> cells = new List<IntVec3>();

        // Public venues: private owners quote automatically; a colony venue
        // remains free until its manual entry price is set.
        public bool chargeAdmission = true;
        public int colonyAdmissionFee;
        public List<AdmissionVisit> admissionVisits = new List<AdmissionVisit>();
        internal int admissionPriceTick = -1, cachedAdmissionPrice;
        internal readonly Dictionary<int, (int tick, int fee, bool allowed)> admissionQuotes =
            new Dictionary<int, (int, int, bool)>();

        public bool autoProduction = true;
        public bool autoRawSupply; // explicit opt-in: may designate natural resource extraction
        public float recruitmentPressure;
        public int payrollStressDays;
        public bool autoHire = true;      // роботодавець сам наймає й звільняє за навантаженням
        public int maxEmployees = 2;      // верхня межа штату
        public float busyEma = 0.5f;      // частка запитів роботи, на які для працівників знайшлось діло у власності
        public float backlogEma;          // згладжена черга роботи у власності (див. EmploymentUtility.SampleBacklog)
        private List<Contract> employees = new List<Contract>();

        public bool autoResidents = true; // автоматично заселяти дружину й дітей власника, коли є вільне ліжко

        private Pawn owner;
        private List<GuestPass> passes = new List<GuestPass>();
        private List<Pawn> residents = new List<Pawn>();
        private Material material;

        // Один (або кілька, якщо клітинок дуже багато) меш на власність;
        // перебудовується лише коли змінився набір клітинок.
        private readonly List<Mesh> meshes = new List<Mesh>();
        private bool meshDirty = true;

        public Pawn Owner => owner;
        public List<Pawn> Residents => residents;
        public List<Contract> Employees => employees;

        public bool IsEmployee(Pawn pawn) { return ContractOf(pawn) != null; }

        public Contract ContractOf(Pawn pawn)
        {
            if (pawn == null) return null;
            for (int i = 0; i < employees.Count; i++)
                if (employees[i].pawn == pawn) return employees[i];
            return null;
        }

        public void RecordWorkCheck(bool found)
        {
            busyEma = Mathf.Lerp(busyEma, found ? 1f : 0f, 0.02f);
        }

        public bool IsResident(Pawn pawn) { return pawn != null && residents.Contains(pawn); }

        public void AddResident(Pawn pawn)
        {
            if (pawn == null || residents.Contains(pawn)) return;
            residents.Add(pawn);
            passes.RemoveAll(g => g.pawn == pawn);
            map?.reachability.ClearCache();
        }

        public void RemoveResident(Pawn pawn)
        {
            if (!residents.Remove(pawn)) return;
            ResidentUtility.ReleaseBed(pawn, this);
            map?.reachability.ClearCache();
        }

        public void SetOwner(Pawn pawn)
        {
            if (pawn != null && !AssetOwnership.ValidOwner(pawn)) return;
            Pawn previous = owner;
            if (previous == pawn) return;
            GameComponent_Assets.Instance?.EnsureMigrated();
            OrderUtility.CancelForArea(this);
            AssetOwnership.TransferArea(this, previous, pawn);
            for (int i = residents.Count - 1; i >= 0; i--) RemoveResident(residents[i]);
            EmploymentUtility.EndAll(this);
            recruitmentPressure = 0f;
            payrollStressDays = 0;
            admissionVisits.Clear();
            admissionQuotes.Clear();
            admissionPriceTick = -1;
            passes.Clear();
            owner = pawn;
            busyEma = 0.5f;
            backlogEma = 0f;
            if (pawn != null) passes.RemoveAll(g => g.pawn == pawn);
            map?.reachability.ClearCache();
            LedgerUtility.RefreshOwner(previous);
            LedgerUtility.RefreshOwner(pawn);
        }

        public void SetType(PrivateZoneType value)
        {
            if (type == value) return;
            OrderUtility.CancelForArea(this);
            for (int i = residents.Count - 1; i >= 0; i--) RemoveResident(residents[i]);
            EmploymentUtility.EndAll(this);
            recruitmentPressure = 0f;
            payrollStressDays = 0;
            admissionVisits.Clear();
            admissionQuotes.Clear();
            admissionPriceTick = -1;
            passes.Clear();
            type = value;
            map?.reachability.ClearCache();
            LedgerUtility.Invalidate(owner);
        }

        // ---------- Запрошення ----------
        public bool HasValidPass(Pawn pawn)
        {
            int now = Find.TickManager.TicksGame;
            for (int i = 0; i < passes.Count; i++)
                if (passes[i].pawn == pawn && passes[i].expireTick > now) return true;
            return false;
        }

        public int ActivePassCount
        {
            get
            {
                int now = Find.TickManager.TicksGame, n = 0;
                foreach (GuestPass g in passes) if (g.pawn != null && g.expireTick > now) n++;
                return n;
            }
        }

        public void Invite(Pawn pawn, int durationTicks)
        {
            if (pawn == null || pawn == owner || residents.Contains(pawn)) return;
            passes.RemoveAll(g => g.pawn == pawn);
            passes.Add(new GuestPass { pawn = pawn, expireTick = Find.TickManager.TicksGame + durationTicks });
            map?.reachability.ClearCache();
        }

        public void RevokeAll()
        {
            passes.Clear();
            map?.reachability.ClearCache();
        }

        public bool PruneExpired()
        {
            int now = Find.TickManager.TicksGame;
            return passes.RemoveAll(g => g.pawn == null || g.pawn.Dead || g.pawn.Destroyed || g.expireTick <= now) > 0;
        }

        // ---------- Малювання ----------
        public void MarkCellsDirty()
        {
            meshDirty = true;
        }

        /// <summary>Звільнити меші й матеріал (власність видалена).</summary>
        public void Dispose()
        {
            foreach (Mesh m in meshes) UnityEngine.Object.Destroy(m);
            meshes.Clear();
            if (material != null)
            {
                UnityEngine.Object.Destroy(material);
                material = null;
            }
        }

        public void Draw(bool edges)
        {
            if (cells.Count == 0) return;
            if (meshDirty) RebuildMeshes();

            if (material == null)
                material = SolidColorMaterials.NewSolidColorMaterial(color, ShaderDatabase.MetaOverlay);
            material.color = color; // зміна кольору не створює новий матеріал

            for (int i = 0; i < meshes.Count; i++)
                Graphics.DrawMesh(meshes[i], Vector3.zero, Quaternion.identity, material, 0);

            if (edges) GenDraw.DrawFieldEdges(cells, new Color(color.r, color.g, color.b, 0.7f));
        }

        private void RebuildMeshes()
        {
            meshDirty = false;
            foreach (Mesh m in meshes) UnityEngine.Object.Destroy(m);
            meshes.Clear();

            float y = AltitudeLayer.MetaOverlays.AltitudeFor();
            var verts = new List<Vector3>();
            var tris = new List<int>();

            for (int i = 0; i < cells.Count; i++)
            {
                IntVec3 c = cells[i];
                int v = verts.Count;
                verts.Add(new Vector3(c.x, y, c.z));
                verts.Add(new Vector3(c.x, y, c.z + 1));
                verts.Add(new Vector3(c.x + 1, y, c.z + 1));
                verts.Add(new Vector3(c.x + 1, y, c.z));
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);

                if (verts.Count >= 40000) FlushMesh(verts, tris); // ліміт Unity: 65535 вершин на меш
            }
            FlushMesh(verts, tris);
        }

        private void FlushMesh(List<Vector3> verts, List<int> tris)
        {
            if (verts.Count == 0) return;
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            meshes.Add(mesh);
            verts.Clear();
            tris.Clear();
        }

        // ---------- Збереження ----------
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id");
            Scribe_Values.Look(ref label, "label");
            Scribe_Values.Look(ref type, "type", PrivateZoneType.Residence);
            Scribe_Values.Look(ref color, "color", DefaultColor);
            Scribe_References.Look(ref owner, "owner");
            Scribe_Collections.Look(ref cells, "cells", LookMode.Value);
            Scribe_Collections.Look(ref passes, "passes", LookMode.Deep);
            Scribe_Values.Look(ref autoResidents, "autoResidents", true);
            Scribe_Collections.Look(ref residents, "residents", LookMode.Reference);
            Scribe_Values.Look(ref autoHire, "autoHire", true);
            Scribe_Values.Look(ref recruitmentPressure, "recruitmentPressureV35", 0f);
            Scribe_Values.Look(ref payrollStressDays, "payrollStressDaysV35", 0);
            Scribe_Values.Look(ref chargeAdmission, "chargeAdmissionV50", true);
            Scribe_Values.Look(ref colonyAdmissionFee, "colonyAdmissionFeeV50", 0);
            Scribe_Collections.Look(ref admissionVisits, "admissionVisitsV50", LookMode.Deep);
            Scribe_Values.Look(ref autoProduction, "autoProduction", true);
            Scribe_Values.Look(ref autoRawSupply, "autoRawSupply", false);
            Scribe_Values.Look(ref maxEmployees, "maxEmployees", 2);
            Scribe_Values.Look(ref busyEma, "busyEma", 0.5f);
            Scribe_Values.Look(ref backlogEma, "backlogEma");
            Scribe_Collections.Look(ref employees, "employees", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (admissionVisits == null) admissionVisits = new List<AdmissionVisit>();
                admissionVisits.RemoveAll(v => v == null || v.pawn == null);
                colonyAdmissionFee = Mathf.Clamp(colonyAdmissionFee, 0, 1000);
                if (cells == null) cells = new List<IntVec3>();
                if (passes == null) passes = new List<GuestPass>();
                if (residents == null) residents = new List<Pawn>();
                residents.RemoveAll(r => r == null);
                if (employees == null) employees = new List<Contract>();
                employees.RemoveAll(c => c == null || c.pawn == null);
                recruitmentPressure = float.IsNaN(recruitmentPressure) ? 0f : Mathf.Clamp01(recruitmentPressure);
                payrollStressDays = Mathf.Clamp(payrollStressDays, 0, 30);
                passes.RemoveAll(g => g == null || g.pawn == null);
                if (label.NullOrEmpty()) label = "PP_PrivateZoneLabel".Translate().ToString();
                meshDirty = true;
            }
        }
    }
}
