using System.Collections.Generic;
using System.Linq;
using Verse;
using RimWorld;

namespace PrivateProperty
{
    /// <summary>Рахунок пішака в банку: скільки кожного ресурсу йому належить.</summary>
    public class BankAccount : IExposable
    {
        public Pawn owner;
        public Dictionary<ThingDef, int> balances = new Dictionary<ThingDef, int>();
        private List<ThingDef> keys;
        private List<int> vals;

        public int Get(ThingDef def)
        {
            return balances.TryGetValue(def, out int v) ? v : 0;
        }

        public void Add(ThingDef def, int n)
        {
            int v = Get(def) + n;
            if (v <= 0) balances.Remove(def);
            else balances[def] = v;
        }

        public void ExposeData()
        {
            Scribe_References.Look(ref owner, "owner");
            Scribe_Collections.Look(ref balances, "balances", LookMode.Def, LookMode.Value, ref keys, ref vals);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (balances == null) balances = new Dictionary<ThingDef, int>();
                foreach (ThingDef d in balances.Keys.Where(k => k == null).ToList()) balances.Remove(d);
            }
        }
    }

    /// <summary>
    /// Глобальний реєстр рахунків. Фізично все лежить у банківських сховищах (склади з роллю «Банк»),
    /// а тут записано, кому що з цього належить. Інваріант: сума рахунків ≤ того, що лежить у сховищах.
    /// </summary>
    public class GameComponent_Bank : GameComponent
    {
        private List<BankAccount> accounts = new List<BankAccount>();
        private int colonySilver;
        public int ColonySilver => colonySilver;

        public bool CanPaySale(Pawn buyer, Pawn seller, int amount, ProductionOrder order = null, bool emergencyFood = false)
        {
            if (!AssetOwnership.ValidOwner(buyer) || amount <= 0 || buyer == seller ||
                TransactionBudget.Available(buyer, order, emergencyFood) < amount) return false;
            return CanReceiveSale(seller, amount);
        }

        // Shared recipient check; forecasting supplies its own already-decremented hypothetical budget.
        internal bool CanReceiveSale(Pawn seller, int amount) => amount > 0 &&
            (seller == null ? colonySilver <= int.MaxValue - amount :
                AssetOwnership.ValidOwner(seller) && Balance(seller, ThingDefOf.Silver) <= int.MaxValue - amount);

        // All changes occur synchronously on the game thread, and the total claims do not change.
        public bool TryPaySale(Pawn buyer, Pawn seller, int amount, ProductionOrder order = null, bool emergencyFood = false)
        {
            if (!CanPaySale(buyer, seller, amount, order, emergencyFood) || !BankUtility.Backed(ThingDefOf.Silver)) return false;
            BankAccount from = AccountOf(buyer, false);
            BankAccount to = seller == null ? null : AccountOf(seller, true);
            // Capacity and identity were validated before either balance is changed.
            from.Add(ThingDefOf.Silver, -amount);
            if (to == null) colonySilver += amount;
            else to.Add(ThingDefOf.Silver, amount);
            LedgerUtility.Invalidate(buyer);
            LedgerUtility.Invalidate(seller);
            TransactionFeedback.Emit(buyer, seller, amount);
            if (emergencyFood) TransactionBudget.ReleaseOpenAfterFood(buyer);
            return true;
        }

        internal bool CreditColony(int amount)
        {
            if (amount <= 0 || colonySilver > int.MaxValue - amount) return false;
            colonySilver += amount;
            return true;
        }

        // A transfer changes claims only; no silver is spawned or removed.
        public bool TryTransferColonyToPawn(Pawn pawn, int amount, ProductionOrder order = null)
        {
            if (!AssetOwnership.ValidOwner(pawn) || amount <= 0 || TransactionBudget.Available(null, order) < amount || !BankUtility.Backed(ThingDefOf.Silver) ||
                Balance(pawn, ThingDefOf.Silver) > int.MaxValue - amount) return false;
            BankAccount to = AccountOf(pawn, true);
            colonySilver -= amount;
            to.Add(ThingDefOf.Silver, amount);
            LedgerUtility.Invalidate(pawn);
            TransactionFeedback.Emit(null, pawn, amount);
            return true;
        }

        public bool TryTransferPawnToColony(Pawn pawn, int amount)
        {
            if (!AssetOwnership.ValidOwner(pawn) || amount <= 0 ||
                TransactionBudget.Available(pawn) < amount || !BankUtility.Backed(ThingDefOf.Silver) || colonySilver > int.MaxValue - amount) return false;
            AccountOf(pawn, false).Add(ThingDefOf.Silver, -amount);
            colonySilver += amount;
            LedgerUtility.Invalidate(pawn);
            TransactionFeedback.Emit(pawn, null, amount);
            return true;
        }

        internal bool DebitColony(int amount)
        {
            if (amount <= 0 || amount > colonySilver) return false;
            colonySilver -= amount;
            return true;
        }

        internal void SetColonySilverAfterLoss(int balance) => colonySilver = balance;

        public GameComponent_Bank(Game game) { }

        public static GameComponent_Bank Instance => Current.Game?.GetComponent<GameComponent_Bank>();

        public List<BankAccount> Accounts => accounts;

        public BankAccount AccountOf(Pawn pawn, bool create)
        {
            if (pawn == null) return null;
            BankAccount a = accounts.Find(x => x.owner == pawn);
            if (a == null && create)
            {
                a = new BankAccount { owner = pawn };
                accounts.Add(a);
            }
            return a;
        }

        public int Balance(Pawn pawn, ThingDef def)
        {
            BankAccount a = AccountOf(pawn, false);
            return a == null ? 0 : a.Get(def);
        }

        public long TotalClaims(ThingDef def)
        {
            long sum = def == ThingDefOf.Silver ? colonySilver : 0;
            foreach (BankAccount a in accounts) sum += a.Get(def);
            return sum;
        }

        public void Credit(Pawn pawn, ThingDef def, int n)
        {
            if (n > 0 && AssetOwnership.ValidOwner(pawn) && def != null && Balance(pawn, def) <= int.MaxValue - n)
            {
                AccountOf(pawn, true).Add(def, n);
                LedgerUtility.Invalidate(pawn);
            }
        }

        public bool Debit(Pawn pawn, ThingDef def, int n)
        {
            if (n <= 0 || Balance(pawn, def) < n) return false;
            AccountOf(pawn, false).Add(def, -n);
            LedgerUtility.Invalidate(pawn);
            return true;
        }

        /// <summary>Переказ між рахунками: лише запис у реєстрі, без руху предметів.</summary>
        public bool TryTransfer(Pawn from, Pawn to, ThingDef def, int n)
        {
            if (!AssetOwnership.ValidOwner(from) || !AssetOwnership.ValidOwner(to) || from == to || def == null || n <= 0 ||
                Balance(to, def) > int.MaxValue - n) return false;
            if (!BankUtility.Backed(def) || def == ThingDefOf.Silver && TransactionBudget.Available(from) < n || !Debit(from, def, n)) return false;
            Credit(to, def, n);
            if (def == ThingDefOf.Silver) TransactionFeedback.Emit(from, to, n);
            return true;
        }

        public IEnumerable<ThingDef> DefsWithClaims()
        {
            return accounts.SelectMany(a => a.balances.Keys)
                .Concat(colonySilver > 0 ? new[] { ThingDefOf.Silver } : Enumerable.Empty<ThingDef>()).Distinct();
        }

        public float WealthOf(Pawn pawn)
        {
            BankAccount a = AccountOf(pawn, false);
            if (a == null) return 0f;
            float w = 0f;
            foreach (KeyValuePair<ThingDef, int> kv in a.balances) w += kv.Key.BaseMarketValue * kv.Value;
            return w;
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % 250 != 0) return;
            BankUtility.Reconcile(this);
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref colonySilver, "colonySilver", 0);
            Scribe_Collections.Look(ref accounts, "accounts", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (accounts == null) accounts = new List<BankAccount>();
                accounts.RemoveAll(a => a == null);
            }
        }
    }
}
